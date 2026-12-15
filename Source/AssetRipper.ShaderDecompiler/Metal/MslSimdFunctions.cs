using AssetRipper.ShaderDecompiler.Metal.Syntax;

namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// Translates Metal's SIMD-group and quad-group functions to HLSL's wave and quad intrinsics (Shader Model 6).
/// </summary>
/// <remarks>
/// <para>
/// A SIMD-group is Metal's wave: <c>simd_sum</c> is <c>WaveActiveSum</c>, <c>simd_broadcast</c> is <c>WaveReadLaneAt</c>,
/// <c>quad_shuffle_xor(x, 1)</c> is <c>QuadReadAcrossX</c>. SPIRV-Cross wraps several of them in helpers
/// (<c>spvSubgroupBroadcast</c>, <c>spvSubgroupBallot</c>, <c>spvQuadSwap</c>), which are translated by name rather than from
/// their bodies, since those use Metal types such as <c>simd_vote</c>.
/// </para>
/// <para>
/// The intrinsics need Shader Model 6, which only DXC compiles, so a stage that uses them sets
/// <see cref="MslStageContext.RequiresWaveOperations"/> and the pass is written with <c>#pragma use_dxc</c> and the wave requirements.
/// </para>
/// </remarks>
internal sealed class MslSimdFunctions(MslStageContext context, MslHelperFunctions helpers)
{
	private const string CountFunction = "mtl_CountBallot";
	private const string CountBelowFunction = "mtl_CountBallotBelow";

	private static readonly Dictionary<string, string> Reductions = new(StringComparer.Ordinal)
	{
		["simd_sum"] = "WaveActiveSum",
		["simd_product"] = "WaveActiveProduct",
		["simd_min"] = "WaveActiveMin",
		["simd_max"] = "WaveActiveMax",
		["simd_and"] = "WaveActiveBitAnd",
		["simd_or"] = "WaveActiveBitOr",
		["simd_xor"] = "WaveActiveBitXor",
		["simd_prefix_exclusive_sum"] = "WavePrefixSum",
		["simd_prefix_exclusive_product"] = "WavePrefixProduct",
		["simd_broadcast_first"] = "WaveReadLaneFirst",
		["spvSubgroupBroadcastFirst"] = "WaveReadLaneFirst",
		["simd_broadcast"] = "WaveReadLaneAt",
		["simd_shuffle"] = "WaveReadLaneAt",
		["spvSubgroupBroadcast"] = "WaveReadLaneAt",
		["spvSubgroupShuffle"] = "WaveReadLaneAt",
		["quad_broadcast"] = "QuadReadLaneAt",
		["quad_shuffle"] = "QuadReadLaneAt",
		["spvQuadBroadcast"] = "QuadReadLaneAt",
	};

	/// <summary>
	/// Translates the SIMD-group or quad-group function <paramref name="name"/> when it is one.
	/// </summary>
	public bool TryTranslate(string name, IReadOnlyList<MslExpression> expressions, IReadOnlyList<MslEmitted> arguments, [NotNullWhen(true)] out MslEmitted? result)
	{
		result = Translate(name, expressions, arguments);
		if (result is not null)
		{
			context.RequiresWaveOperations = true;
		}
		return result is not null;
	}

	private MslEmitted? Translate(string name, IReadOnlyList<MslExpression> expressions, IReadOnlyList<MslEmitted> arguments)
	{
		if (Reductions.TryGetValue(name, out string? intrinsic) && arguments.Count >= 1)
		{
			string list = string.Join(", ", arguments.Select(a => a.Wrap(MslPrecedence.Assignment)));
			return MslEmitted.Value($"{intrinsic}({list})", arguments[0].Type, MslPrecedence.Primary);
		}
		switch (name, arguments.Count)
		{
			case ("simd_all", 1):
				return Call("WaveActiveAllTrue", arguments, MslType.Bool);
			case ("simd_any", 1):
				return Call("WaveActiveAnyTrue", arguments, MslType.Bool);
			case ("simd_is_first", 0):
				return MslEmitted.Value("WaveIsFirstLane()", MslType.Bool, MslPrecedence.Primary);
			case ("simd_ballot" or "spvSubgroupBallot", 1):
				return Call("WaveActiveBallot", arguments, MslType.CreateVector(MslScalarType.UInt, 4));
			case ("simd_active_threads_mask", 0):
				return MslEmitted.Value("WaveActiveBallot(true)", MslType.CreateVector(MslScalarType.UInt, 4), MslPrecedence.Primary);
			case ("simd_prefix_inclusive_sum", 1):
				return MslEmitted.Value($"WavePrefixSum({arguments[0].Text}) + {arguments[0].Wrap(MslPrecedence.Multiplicative)}", arguments[0].Type, MslPrecedence.Additive);
			case ("simd_prefix_inclusive_product", 1):
				return MslEmitted.Value($"WavePrefixProduct({arguments[0].Text}) * {arguments[0].Wrap(MslPrecedence.Unary)}", arguments[0].Type, MslPrecedence.Multiplicative);
			case ("simd_shuffle_xor" or "spvSubgroupShuffleXor", 2):
				return MslEmitted.Value($"WaveReadLaneAt({arguments[0].Text}, WaveGetLaneIndex() ^ {arguments[1].Wrap(MslPrecedence.BitwiseXor + 1)})", arguments[0].Type, MslPrecedence.Primary);
			case ("quad_shuffle_xor", 2):
			case ("spvQuadSwap", 2):
				return QuadSwap(name, expressions[1], arguments);
			case ("spvSubgroupBallotBitCount", 1):
				return BallotCount(expressions[0], arguments[0], "WaveActiveCountBits");
			case ("spvSubgroupBallotExclusiveBitCount", 2):
				return BallotCount(expressions[0], arguments[0], "WavePrefixCountBits");
			case ("spvSubgroupBallotBitExtract", 2):
				return MslEmitted.Value($"(({arguments[0].Wrap(MslPrecedence.Postfix)}[{arguments[1].Wrap(MslPrecedence.Multiplicative)} / 32] >> ({arguments[1].Wrap(MslPrecedence.Multiplicative)} % 32)) & 1) != 0", MslType.Bool, MslPrecedence.Equality);
		}
		return null;
	}

	private static MslEmitted Call(string intrinsic, IReadOnlyList<MslEmitted> arguments, MslType type)
	{
		return MslEmitted.Value($"{intrinsic}({string.Join(", ", arguments.Select(a => a.Wrap(MslPrecedence.Assignment)))})", type, MslPrecedence.Primary);
	}

	/// <summary>
	/// <c>quad_shuffle_xor(x, mask)</c> and SPIRV-Cross's <c>spvQuadSwap(x, direction)</c>: the lane across the quad horizontally,
	/// vertically or diagonally.
	/// </summary>
	private MslEmitted? QuadSwap(string name, MslExpression selector, IReadOnlyList<MslEmitted> arguments)
	{
		if (context.Constants.TryEvaluate(selector) is not { } value)
		{
			return name == "quad_shuffle_xor"
				? MslEmitted.Value($"QuadReadLaneAt({arguments[0].Text}, (WaveGetLaneIndex() ^ {arguments[1].Wrap(MslPrecedence.BitwiseXor + 1)}) & 3)", arguments[0].Type, MslPrecedence.Primary)
				: null;
		}
		// quad_shuffle_xor takes a lane mask (1, 2, 3); spvQuadSwap takes SPIR-V's direction (0 horizontal, 1 vertical, 2 diagonal).
		long direction = name == "spvQuadSwap" ? value.Integer + 1 : value.Integer;
		string? intrinsic = direction switch
		{
			1 => "QuadReadAcrossX",
			2 => "QuadReadAcrossY",
			3 => "QuadReadAcrossDiagonal",
			_ => null,
		};
		return intrinsic is null ? null : MslEmitted.Value($"{intrinsic}({arguments[0].Text})", arguments[0].Type, MslPrecedence.Primary);
	}

	/// <summary>
	/// Counts the bits of a ballot. A ballot of a condition is HLSL's count of lanes where it holds; another ballot is counted
	/// by word, for <c>WavePrefixCountBits</c> only up to the current lane.
	/// </summary>
	private MslEmitted BallotCount(MslExpression ballot, MslEmitted value, string intrinsic)
	{
		if (ballot is MslCallExpression { FunctionName: "spvSubgroupBallot" or "simd_ballot", Arguments.Count: 1 } && value.Text.StartsWith("WaveActiveBallot(", StringComparison.Ordinal) && value.Text.EndsWith(')'))
		{
			string condition = value.Text["WaveActiveBallot(".Length..^1];
			return MslEmitted.Value($"{intrinsic}({condition})", MslType.UInt, MslPrecedence.Primary);
		}
		if (intrinsic == "WaveActiveCountBits")
		{
			helpers.RequestFunction(CountFunction + "(uint4)",
			() => [$"uint {CountFunction}(uint4 ballot)", "{", "\tuint4 counts = countbits(ballot);", "\treturn counts.x + counts.y + counts.z + counts.w;", "}"]);
			return MslEmitted.Value($"{CountFunction}({value.Text})", MslType.UInt, MslPrecedence.Primary);
		}
		helpers.RequestFunction(CountBelowFunction + "(uint4)",
		() =>
		[
			$"uint {CountBelowFunction}(uint4 ballot)",
			"{",
			"\t// Only the bits of the lanes below this one are counted: per word of 32 lanes, none, some or all of them.",
			"\tuint4 lanes = (uint4)clamp((int)WaveGetLaneIndex() - int4(0, 32, 64, 96), 0, 32);",
			"\tuint4 full = (uint4)(lanes >= 32u);",
			"\tuint4 below = full * 0xFFFFFFFFu + (1u - full) * ((1u << lanes) - 1u);",
			"\tuint4 counts = countbits(ballot & below);",
			"\treturn counts.x + counts.y + counts.z + counts.w;",
			"}",
		]);
		return MslEmitted.Value($"{CountBelowFunction}({value.Text})", MslType.UInt, MslPrecedence.Primary);
	}
}
