using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Vulkan;

internal sealed partial class SpirvToUsil
{
	/// <summary>
	/// The <c>#pragma require</c> feature of WaveActiveAnyTrue, WaveActiveAllTrue and WaveActiveAllEqual.
	/// </summary>
	private const string WaveVoteFeature = "WaveVote";

	/// <summary>
	/// The <c>#pragma require</c> feature of the ballot functions and their bit counts.
	/// </summary>
	private const string WaveBallotFeature = "WaveBallot";

	/// <summary>
	/// The <c>#pragma require</c> feature of the wave reductions and prefix operations.
	/// </summary>
	private const string WaveMathFeature = "WaveMath";

	/// <summary>
	/// The <c>#pragma require</c> feature of the quad read functions.
	/// </summary>
	private const string QuadShuffleFeature = "QuadShuffle";

	/// <summary>
	/// The subgroup scope of SPIR-V, the only one HLSL's wave functions have.
	/// </summary>
	private const uint SubgroupScope = 3;

	/// <summary>
	/// The group operation of OpGroupNonUniform arithmetic over the whole wave.
	/// </summary>
	private const uint ReduceOperation = 0;

	/// <summary>
	/// The group operation of OpGroupNonUniform arithmetic over the lanes up to and including this one.
	/// </summary>
	private const uint InclusiveScanOperation = 1;

	/// <summary>
	/// The group operation of OpGroupNonUniform arithmetic over the lanes before this one.
	/// </summary>
	private const uint ExclusiveScanOperation = 2;

	/// <summary>
	/// Converts the GLSL.std.450 functions that HLSL has as functions of its own, or that are a short sequence of them: the
	/// inverse and hyperbolic trigonometric functions, <c>refract</c>, <c>ldexp</c>, <c>modf</c> and attribute
	/// interpolation. DXC writes them; HLSLcc's programs, compiled from DXBC, have none.
	/// </summary>
	/// <returns>Whether the function was converted.</returns>
	private bool TryConvertExtendedIntrinsic(SpirvInstruction instruction, GlslStd450 function)
	{
		switch (function)
		{
			case GlslStd450.Asin:
				return FloatIntrinsic(instruction, "asin", 1);
			case GlslStd450.Acos:
				return FloatIntrinsic(instruction, "acos", 1);
			case GlslStd450.Atan:
				return FloatIntrinsic(instruction, "atan", 1);
			case GlslStd450.Atan2:
				return FloatIntrinsic(instruction, "atan2", 2);
			case GlslStd450.Sinh:
				return FloatIntrinsic(instruction, "sinh", 1);
			case GlslStd450.Cosh:
				return FloatIntrinsic(instruction, "cosh", 1);
			case GlslStd450.Tanh:
				return FloatIntrinsic(instruction, "tanh", 1);
			case GlslStd450.Asinh:
			case GlslStd450.Acosh:
				{
					// log(x + sqrt(x * x ± 1)).
					UsilOperand dest = DefineResult(instruction);
					int count = dest.Mask.Length;
					UsilOperand square = NewTemporary(count);
					Emit(UsilInstructionType.MultiplyAdd, square, Argument(instruction, 0, count), Argument(instruction, 0, count), FloatImmediate(function == GlslStd450.Asinh ? 1.0f : -1.0f, count));
					Emit(UsilInstructionType.SquareRoot, Copy(square), Copy(square));
					Emit(UsilInstructionType.Add, Copy(square), Copy(square), Argument(instruction, 0, count));
					EmitFloatCall(dest, "log", Copy(square));
				}
				return true;
			case GlslStd450.Atanh:
				{
					// 0.5 * log((1 + x) / (1 - x)).
					UsilOperand dest = DefineResult(instruction);
					int count = dest.Mask.Length;
					UsilOperand numerator = NewTemporary(count);
					UsilOperand denominator = NewTemporary(count);
					Emit(UsilInstructionType.Add, numerator, FloatImmediate(1.0f, count), Argument(instruction, 0, count));
					UsilOperand negated = Argument(instruction, 0, count);
					negated.Negative = true;
					Emit(UsilInstructionType.Add, denominator, FloatImmediate(1.0f, count), negated);
					Emit(UsilInstructionType.Divide, Copy(numerator), Copy(numerator), Copy(denominator));
					UsilOperand logarithm = NewTemporary(count);
					EmitFloatCall(logarithm, "log", Copy(numerator));
					Emit(UsilInstructionType.Multiply, dest, Copy(logarithm), FloatImmediate(0.5f, count));
				}
				return true;
			case GlslStd450.Refract:
				{
					UsilOperand dest = DefineResult(instruction);
					int count = dest.Mask.Length;
					UsilIntrinsic intrinsic = new("refract", UsilValueKind.Float, UsilValueKind.Float, UsilValueKind.Float, UsilValueKind.Float);
					Emit(UsilInstructionType.Intrinsic, dest, Argument(instruction, 0, count), Argument(instruction, 1, count), Argument(instruction, 2, 1)).Intrinsic = intrinsic;
				}
				return true;
			case GlslStd450.Ldexp:
				{
					// x * exp2(e), with the integer exponent converted to float.
					UsilOperand dest = DefineResult(instruction);
					int count = dest.Mask.Length;
					UsilOperand scale = NewTemporary(count);
					Emit(UsilInstructionType.IntToFloat, scale, Argument(instruction, 1, count));
					Emit(UsilInstructionType.Exponent2, Copy(scale), Copy(scale));
					Emit(UsilInstructionType.Multiply, dest, Argument(instruction, 0, count), Copy(scale));
				}
				return true;
			case GlslStd450.Determinant:
				return ConvertDeterminant(instruction);
			case GlslStd450.Modf:
				return ConvertModf(instruction);
			case GlslStd450.ModfStruct:
				return ConvertModfStruct(instruction);
			case GlslStd450.InterpolateAtCentroid:
			case GlslStd450.InterpolateAtSample:
			case GlslStd450.InterpolateAtOffset:
				return ConvertInterpolateAt(instruction, function);
			default:
				return false;
		}
	}

	/// <summary>
	/// A float function of HLSL with <paramref name="arguments"/> arguments of the result's size.
	/// </summary>
	private bool FloatIntrinsic(SpirvInstruction instruction, string name, int arguments)
	{
		UsilOperand dest = DefineResult(instruction);
		int count = dest.Mask.Length;
		UsilOperand[] sources = new UsilOperand[arguments];
		UsilValueKind[] kinds = new UsilValueKind[arguments];
		for (int i = 0; i < arguments; i++)
		{
			sources[i] = Argument(instruction, i, count);
			kinds[i] = UsilValueKind.Float;
		}
		Emit(UsilInstructionType.Intrinsic, dest, sources).Intrinsic = new UsilIntrinsic(name, UsilValueKind.Float, kinds);
		return true;
	}

	private void EmitFloatCall(UsilOperand dest, string name, UsilOperand source)
	{
		Emit(UsilInstructionType.Intrinsic, dest, source).Intrinsic = new UsilIntrinsic(name, UsilValueKind.Float, UsilValueKind.Float);
	}

	/// <summary>
	/// The determinant of a 2x2, 3x3 or 4x4 matrix, from its vectors (the determinant of the transpose is the same).
	/// </summary>
	/// <remarks>
	/// 2x2: <c>a.x * b.y - b.x * a.y</c>. 3x3: <c>dot(a, cross(b, c))</c>. 4x4: the six 2x2 minors of the first two
	/// vectors times the complementary minors of the last two, as two dot products.
	/// </remarks>
	private bool ConvertDeterminant(SpirvInstruction instruction)
	{
		SpirvValue matrix = GetValue(instruction[4]);
		if (matrix.Elements is not { } vectors || vectors.Any(v => v.Operand is null || v.Count != vectors.Length) || vectors.Length is < 2 or > 4)
		{
			return false;
		}
		UsilOperand[] v = vectors.Select(e => Copy(e.Operand!)).ToArray();
		UsilOperand dest = DefineResult(instruction);
		switch (v.Length)
		{
			case 2:
				{
					UsilOperand product = NewTemporary(1);
					Emit(UsilInstructionType.Multiply, product, Select(v[1], [0]), Select(v[0], [1]));
					UsilOperand negated = Copy(product);
					negated.Negative = true;
					Emit(UsilInstructionType.MultiplyAdd, dest, Select(v[0], [0]), Select(v[1], [1]), negated);
				}
				break;
			case 3:
				{
					// cross(b, c) = b.yzx * c.zxy - b.zxy * c.yzx.
					UsilOperand product = NewTemporary(3);
					Emit(UsilInstructionType.Multiply, product, Select(v[1], [2, 0, 1]), Select(v[2], [1, 2, 0]));
					UsilOperand negated = Copy(product);
					negated.Negative = true;
					UsilOperand cross = NewTemporary(3);
					Emit(UsilInstructionType.MultiplyAdd, cross, Select(v[1], [1, 2, 0]), Select(v[2], [2, 0, 1]), negated);
					Emit(UsilInstructionType.DotProduct3, dest, v[0], Copy(cross));
				}
				break;
			default:
				{
					UsilOperand front = Minors(v[0], v[1], out UsilOperand frontRest);
					UsilOperand back = Minors(v[2], v[3], out UsilOperand backRest);
					// (c5, -c4, c3, c2) and (-c1, c0) pair with (s0, s1, s2, s3) and (s4, s5).
					UsilOperand pairedFront = NewTemporary(4);
					EmitMove(RegisterOperand(UsilOperandType.TempRegister, pairedFront.RegisterIndex, [0]), Select(Copy(backRest), [1]));
					UsilOperand negatedC4 = Select(Copy(backRest), [0]);
					negatedC4.Negative = true;
					EmitMove(RegisterOperand(UsilOperandType.TempRegister, pairedFront.RegisterIndex, [1]), negatedC4);
					EmitMove(RegisterOperand(UsilOperandType.TempRegister, pairedFront.RegisterIndex, [2, 3]), Select(Copy(back), [3, 2]));
					UsilOperand pairedRest = NewTemporary(2);
					UsilOperand negatedC1 = Select(Copy(back), [1]);
					negatedC1.Negative = true;
					EmitMove(RegisterOperand(UsilOperandType.TempRegister, pairedRest.RegisterIndex, [0]), negatedC1);
					EmitMove(RegisterOperand(UsilOperandType.TempRegister, pairedRest.RegisterIndex, [1]), Select(Copy(back), [0]));
					UsilOperand sum = NewTemporary(1);
					Emit(UsilInstructionType.DotProduct4, sum, Copy(front), Copy(pairedFront));
					UsilOperand rest = NewTemporary(1);
					Emit(UsilInstructionType.DotProduct2, rest, Copy(frontRest), Copy(pairedRest));
					Emit(UsilInstructionType.Add, dest, Copy(sum), Copy(rest));
				}
				break;
		}
		return true;
	}

	/// <summary>
	/// The six 2x2 minors of two 4-vectors <c>a</c> and <c>b</c>: (xy, xz, xw, yz) and, in <paramref name="rest"/>, (yw, zw),
	/// each <c>a.i * b.j - b.i * a.j</c>.
	/// </summary>
	private UsilOperand Minors(UsilOperand a, UsilOperand b, out UsilOperand rest)
	{
		UsilOperand product = NewTemporary(4);
		Emit(UsilInstructionType.Multiply, product, Select(b, [0, 0, 0, 1]), Select(a, [1, 2, 3, 2]));
		UsilOperand negated = Copy(product);
		negated.Negative = true;
		UsilOperand minors = NewTemporary(4);
		Emit(UsilInstructionType.MultiplyAdd, minors, Select(a, [0, 0, 0, 1]), Select(b, [1, 2, 3, 2]), negated);
		UsilOperand restProduct = NewTemporary(2);
		Emit(UsilInstructionType.Multiply, restProduct, Select(b, [1, 2]), Select(a, [3, 3]));
		UsilOperand restNegated = Copy(restProduct);
		restNegated.Negative = true;
		UsilOperand restMinors = NewTemporary(2);
		Emit(UsilInstructionType.MultiplyAdd, restMinors, Select(a, [1, 2]), Select(b, [3, 3]), restNegated);
		rest = Copy(restMinors);
		return Copy(minors);
	}

	/// <summary>
	/// <c>modf(x, out i)</c>: the whole part, truncated, is stored through the pointer, the result is the fraction.
	/// </summary>
	private bool ConvertModf(SpirvInstruction instruction)
	{
		int count = GetComponentCount(GetResultType(instruction));
		UsilOperand whole = NewTemporary(count);
		Emit(UsilInstructionType.Truncate, whole, Argument(instruction, 0, count));
		StoreValue(ResolvePointer(instruction[5]), new SpirvValue(Copy(whole), UsilValueKind.Float), instruction);
		UsilOperand dest = DefineResult(instruction);
		UsilOperand negated = Copy(whole);
		negated.Negative = true;
		Emit(UsilInstructionType.Add, dest, Argument(instruction, 0, count), negated);
		return true;
	}

	/// <summary>
	/// <c>modf</c> returning both parts as a struct: the fraction first, then the whole part.
	/// </summary>
	private bool ConvertModfStruct(SpirvInstruction instruction)
	{
		SpirvType type = GetResultType(instruction);
		if (type.Kind != SpirvTypeKind.Struct || type.Members.Length != 2)
		{
			return false;
		}
		int count = GetComponentCount(module.GetType(type.Members[0]));
		UsilOperand whole = NewTemporary(count);
		UsilOperand fraction = NewTemporary(count);
		Emit(UsilInstructionType.Truncate, whole, Argument(instruction, 0, count));
		UsilOperand negated = Copy(whole);
		negated.Negative = true;
		Emit(UsilInstructionType.Add, fraction, Argument(instruction, 0, count), negated);
		values[instruction[1]] = new SpirvValue([new SpirvValue(Copy(fraction), UsilValueKind.Float), new SpirvValue(Copy(whole), UsilValueKind.Float)]);
		return true;
	}

	/// <summary>
	/// Converts interpolation at the centroid, a sample or an offset to HLSL's EvaluateAttribute functions, which take the
	/// input attribute itself.
	/// </summary>
	/// <remarks>
	/// HLSL evaluates at an offset on the 16 by 16 grid of the pixel, in 1/16 pixel units, from -8 to 7; SPIR-V takes the
	/// offset in pixels. Neither compiler converts between the two: DXC converts the HLSL grid offset to float as it is, and
	/// HLSLcc passes DXBC's grid offset as it is, which Vulkan clamps to its offset range. The offset is therefore the grid
	/// offset of the original program, and the decompiled program evaluates where the original Direct3D program did.
	/// </remarks>
	private bool ConvertInterpolateAt(SpirvInstruction instruction, GlslStd450 function)
	{
		AccessPath path = ResolvePointer(instruction[4]);
		UsilOperand? attribute = GetLocation(path, out Variable variable);
		if (attribute is null || variable.Kind != VariableKind.Input || attribute.OperandType != UsilOperandType.InputRegister)
		{
			return false;
		}
		UsilOperand dest = DefineResult(instruction);
		UsilIntrinsic intrinsic;
		UsilInstruction call;
		switch (function)
		{
			case GlslStd450.InterpolateAtCentroid:
				intrinsic = new UsilIntrinsic("EvaluateAttributeCentroid", UsilValueKind.Float, UsilValueKind.Float);
				call = Emit(UsilInstructionType.Intrinsic, dest, attribute);
				break;
			case GlslStd450.InterpolateAtSample:
				intrinsic = new UsilIntrinsic("EvaluateAttributeAtSample", UsilValueKind.Float, UsilValueKind.Float, UsilValueKind.UInt);
				call = Emit(UsilInstructionType.Intrinsic, dest, attribute, Argument(instruction, 1, 1));
				break;
			default:
				intrinsic = new UsilIntrinsic("EvaluateAttributeSnapped", UsilValueKind.Float, UsilValueKind.Float, UsilValueKind.Int);
				call = Emit(UsilInstructionType.Intrinsic, dest, attribute, SnapOffset(Argument(instruction, 1, 2)));
				break;
		}
		intrinsic.ReadsInputAttribute = true;
		call.Intrinsic = intrinsic;
		NeedsShaderModel5 = true;
		return true;
	}

	/// <summary>
	/// The grid offset of EvaluateAttributeSnapped for an InterpolateAtOffset offset, see <see cref="ConvertInterpolateAt"/>.
	/// </summary>
	private UsilOperand SnapOffset(UsilOperand offset)
	{
		if (offset.OperandType == UsilOperandType.ImmediateFloat)
		{
			UsilOperand constant = IntImmediate(0, 2);
			constant.ImmInt = offset.ImmFloat.Select(f => float.IsFinite(f) ? (int)Math.Clamp(MathF.Round(f), -8.0f, 7.0f) : 0).ToArray();
			return constant;
		}
		UsilOperand grid = NewTemporary(2);
		Emit(UsilInstructionType.FloatToInt, grid, offset);
		EmitInteger(UsilInstructionType.Maximum, false, Copy(grid), Copy(grid), IntImmediate(-8, 2));
		EmitInteger(UsilInstructionType.Minimum, false, Copy(grid), Copy(grid), IntImmediate(7, 2));
		return Copy(grid);
	}

	/// <summary>
	/// Converts a subgroup operation to the HLSL wave or quad function it was compiled from, and records the
	/// <c>#pragma require</c> feature it needs.
	/// </summary>
	/// <returns>Whether the operation was converted; otherwise it is reported as unsupported.</returns>
	private bool TryConvertGroupNonUniform(SpirvInstruction instruction)
	{
		if (!module.TryGetConstantValue(instruction[2], out uint scope) || scope != SubgroupScope)
		{
			return false;
		}
		UsilValueKind kind = GetKind(GetResultType(instruction));
		bool boolean = GetScalarType(GetResultType(instruction)).Kind == SpirvTypeKind.Bool;
		UsilValueKind valueKind = boolean ? UsilValueKind.Bool : kind;
		switch (instruction.Op)
		{
			case SpirvOp.GroupNonUniformElect:
				return WaveCall(instruction, "WaveIsFirstLane", UsilValueKind.Bool, WaveBasicFeature);
			case SpirvOp.GroupNonUniformAll:
				return WaveCall(instruction, "WaveActiveAllTrue", UsilValueKind.Bool, WaveVoteFeature, (instruction[3], UsilValueKind.Bool));
			case SpirvOp.GroupNonUniformAny:
				return WaveCall(instruction, "WaveActiveAnyTrue", UsilValueKind.Bool, WaveVoteFeature, (instruction[3], UsilValueKind.Bool));
			case SpirvOp.GroupNonUniformAllEqual:
				return WaveCall(instruction, "WaveActiveAllEqual", UsilValueKind.Bool, WaveVoteFeature, (instruction[3], ValueKindOf(instruction[3])));
			case SpirvOp.GroupNonUniformBroadcast:
				return WaveCall(instruction, "WaveReadLaneAt", valueKind, WaveBasicFeature, (instruction[3], valueKind), (instruction[4], UsilValueKind.UInt));
			case SpirvOp.GroupNonUniformShuffle:
				// WaveReadLaneAt with a lane index that differs between lanes.
				return WaveCall(instruction, "WaveReadLaneAt", valueKind, WaveBasicFeature, (instruction[3], valueKind), (instruction[4], UsilValueKind.UInt));
			case SpirvOp.GroupNonUniformBroadcastFirst:
				return WaveCall(instruction, "WaveReadLaneFirst", valueKind, WaveBasicFeature, (instruction[3], valueKind));
			case SpirvOp.GroupNonUniformBallot:
				return WaveCall(instruction, "WaveActiveBallot", UsilValueKind.UInt, WaveBallotFeature, (instruction[3], UsilValueKind.Bool));
			case SpirvOp.GroupNonUniformBallotBitCount:
				return ConvertBallotBitCount(instruction);
			case SpirvOp.GroupNonUniformIAdd:
			case SpirvOp.GroupNonUniformFAdd:
				return ConvertWaveArithmetic(instruction, "WaveActiveSum", "WavePrefixSum", UsilInstructionType.Add);
			case SpirvOp.GroupNonUniformIMul:
			case SpirvOp.GroupNonUniformFMul:
				return ConvertWaveArithmetic(instruction, "WaveActiveProduct", "WavePrefixProduct", UsilInstructionType.Multiply);
			case SpirvOp.GroupNonUniformSMin:
			case SpirvOp.GroupNonUniformUMin:
			case SpirvOp.GroupNonUniformFMin:
				return ConvertWaveArithmetic(instruction, "WaveActiveMin", null, null);
			case SpirvOp.GroupNonUniformSMax:
			case SpirvOp.GroupNonUniformUMax:
			case SpirvOp.GroupNonUniformFMax:
				return ConvertWaveArithmetic(instruction, "WaveActiveMax", null, null);
			case SpirvOp.GroupNonUniformBitwiseAnd:
				return ConvertWaveArithmetic(instruction, "WaveActiveBitAnd", null, null);
			case SpirvOp.GroupNonUniformBitwiseOr:
				return ConvertWaveArithmetic(instruction, "WaveActiveBitOr", null, null);
			case SpirvOp.GroupNonUniformBitwiseXor:
				return ConvertWaveArithmetic(instruction, "WaveActiveBitXor", null, null);
			case SpirvOp.GroupNonUniformLogicalAnd:
				return instruction[3] == ReduceOperation && WaveCall(instruction, "WaveActiveAllTrue", UsilValueKind.Bool, WaveVoteFeature, (instruction[4], UsilValueKind.Bool));
			case SpirvOp.GroupNonUniformLogicalOr:
				return instruction[3] == ReduceOperation && WaveCall(instruction, "WaveActiveAnyTrue", UsilValueKind.Bool, WaveVoteFeature, (instruction[4], UsilValueKind.Bool));
			case SpirvOp.GroupNonUniformQuadBroadcast:
				return WaveCall(instruction, "QuadReadLaneAt", valueKind, QuadShuffleFeature, (instruction[3], valueKind), (instruction[4], UsilValueKind.UInt));
			case SpirvOp.GroupNonUniformQuadSwap:
				{
					if (!module.TryGetConstantValue(instruction[4], out uint direction) || direction > 2)
					{
						return false;
					}
					string name = direction switch
					{
						0 => "QuadReadAcrossX",
						1 => "QuadReadAcrossY",
						_ => "QuadReadAcrossDiagonal",
					};
					return WaveCall(instruction, name, valueKind, QuadShuffleFeature, (instruction[3], valueKind));
				}
			default:
				return false;
		}
	}

	/// <summary>
	/// The type a value is read as by a wave function: bool for booleans, otherwise its stored kind.
	/// </summary>
	private UsilValueKind ValueKindOf(uint id)
	{
		SpirvType? type = module.GetValueType(id);
		if (type is null)
		{
			return GetValue(id).Kind;
		}
		return GetScalarType(type).Kind == SpirvTypeKind.Bool ? UsilValueKind.Bool : GetKind(type);
	}

	/// <summary>
	/// Emits a wave function whose result defines <paramref name="instruction"/>'s value.
	/// </summary>
	private bool WaveCall(SpirvInstruction instruction, string name, UsilValueKind resultKind, string feature, params (uint Id, UsilValueKind Kind)[] arguments)
	{
		UsilOperand dest = DefineResult(instruction);
		UsilOperand[] sources = new UsilOperand[arguments.Length];
		UsilValueKind[] kinds = new UsilValueKind[arguments.Length];
		for (int i = 0; i < arguments.Length; i++)
		{
			sources[i] = Read(arguments[i].Id);
			kinds[i] = arguments[i].Kind;
		}
		UsilIntrinsic intrinsic = new(name, resultKind, kinds);
		intrinsic.ResultComponents = string.Equals(name, "WaveActiveBallot", StringComparison.Ordinal) ? 4 : 1;
		intrinsic.RequiredFeature = feature;
		Program.RequiredFeatures.Add(feature);
		Emit(UsilInstructionType.Intrinsic, dest, sources).Intrinsic = intrinsic;
		return true;
	}

	/// <summary>
	/// A wave reduction or prefix operation. SPIR-V's inclusive scan is the exclusive one combined with the lane's own value,
	/// for the operations HLSL has a prefix function for.
	/// </summary>
	private bool ConvertWaveArithmetic(SpirvInstruction instruction, string reduce, string? prefix, UsilInstructionType? combine)
	{
		uint operation = instruction[3];
		uint value = instruction[4];
		if (instruction.OperandCount > 5)
		{
			// A clustered operation, which HLSL does not have.
			return false;
		}
		UsilValueKind kind = GetKind(GetResultType(instruction));
		bool integer = kind != UsilValueKind.Float;
		if (operation == ReduceOperation)
		{
			return WaveCall(instruction, reduce, kind, WaveMathFeature, (value, kind));
		}
		if (prefix is null || combine is not { } combineType || operation is not (InclusiveScanOperation or ExclusiveScanOperation))
		{
			return false;
		}
		if (operation == ExclusiveScanOperation)
		{
			return WaveCall(instruction, prefix, kind, WaveMathFeature, (value, kind));
		}
		UsilOperand dest = DefineResult(instruction);
		int count = dest.Mask.Length;
		UsilOperand scan = NewTemporary(count);
		UsilIntrinsic intrinsic = new(prefix, kind, kind);
		intrinsic.RequiredFeature = WaveMathFeature;
		Program.RequiredFeatures.Add(WaveMathFeature);
		Emit(UsilInstructionType.Intrinsic, scan, Read(value, count)).Intrinsic = intrinsic;
		if (integer)
		{
			EmitInteger(combineType, kind == UsilValueKind.UInt, dest, Copy(scan), Read(value, count));
		}
		else
		{
			Emit(combineType, dest, Copy(scan), Read(value, count));
		}
		return true;
	}

	/// <summary>
	/// Counts the set bits of a ballot: WaveActiveCountBits and WavePrefixCountBits when the ballot is of a condition in
	/// this program, which is how DXC compiles them, otherwise the bit counts of its four words.
	/// </summary>
	private bool ConvertBallotBitCount(SpirvInstruction instruction)
	{
		uint operation = instruction[3];
		uint ballot = instruction[4];
		if (module.Definitions.TryGetValue(ballot, out SpirvInstruction? definition) && definition.Op == SpirvOp.GroupNonUniformBallot
			&& module.TryGetConstantValue(definition[2], out uint scope) && scope == SubgroupScope)
		{
			string? name = operation switch
			{
				ReduceOperation => "WaveActiveCountBits",
				ExclusiveScanOperation => "WavePrefixCountBits",
				_ => null,
			};
			if (name is not null)
			{
				return WaveCall(instruction, name, UsilValueKind.UInt, WaveBallotFeature, (definition[3], UsilValueKind.Bool));
			}
		}
		if (operation != ReduceOperation)
		{
			return false;
		}
		UsilOperand mask = Read(ballot, 4);
		UsilOperand dest = DefineResult(instruction);
		UsilOperand bits = NewTemporary(4);
		Emit(UsilInstructionType.CountBits, bits, mask);
		UsilOperand sum = NewTemporary(1);
		EmitInteger(UsilInstructionType.Add, true, sum, Select(Copy(bits), [0]), Select(Copy(bits), [1]));
		EmitInteger(UsilInstructionType.Add, true, Copy(sum), Copy(sum), Select(Copy(bits), [2]));
		EmitInteger(UsilInstructionType.Add, true, dest, Copy(sum), Select(Copy(bits), [3]));
		NeedsShaderModel5 = true;
		return true;
	}

	/// <summary>
	/// Converts a memory barrier of a fragment stage to the matching HLSL barrier function.
	/// </summary>
	/// <remarks>
	/// Barriers with group synchronization only exist in compute stages; a memory barrier keeps the order of a fragment
	/// stage's writes to buffers and images. A pixel shader has no group shared memory, and Shader Model 5 only allows
	/// DeviceMemoryBarrier in one (GroupMemoryBarrier and AllMemoryBarrier fail with X3664), which is what a DXBC
	/// <c>sync_uglobal</c> was compiled from. glslang's <c>memoryBarrier()</c>, which HLSLcc writes for it, also sets the
	/// workgroup memory bit, so every barrier on any memory becomes DeviceMemoryBarrier. Direct3D's barrier functions are for
	/// pixel and compute shaders, so in a vertex stage the barrier is left out, as before.
	/// </remarks>
	private bool TryConvertMemoryBarrier(SpirvInstruction instruction)
	{
		if (entryPoint.Model != SpirvExecutionModel.Fragment)
		{
			return true;
		}
		if (!module.TryGetConstantValue(instruction[1], out uint semantics))
		{
			return false;
		}
		// Uniform, workgroup, cross-workgroup, atomic counter and image memory.
		const uint AnyMemory = 0x40 | 0x100 | 0x200 | 0x400 | 0x800;
		if ((semantics & AnyMemory) == 0)
		{
			return true;
		}
		UsilInstruction call = new();
		call.InstructionType = UsilInstructionType.Intrinsic;
		call.Intrinsic = new UsilIntrinsic("DeviceMemoryBarrier", null);
		Program.Instructions.Add(call);
		NeedsShaderModel5 = true;
		return true;
	}
}
