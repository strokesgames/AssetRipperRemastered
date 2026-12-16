using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Usil.Metadders;
using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Readability;

/// <summary>
/// Compiles a vertex and fragment shader, decompiles both programs with and without the readable forms, and compiles
/// both decompiled sources again.
/// </summary>
/// <remarks>
/// The readable forms must not change what the code computes, so the readable source must compile to exactly the program
/// the other source compiles to, instruction for instruction, or to exactly the original program, which a rebuilt
/// function call can match more closely than its expanded form.
/// </remarks>
internal static class ReadableFormsRoundTrip
{
	private const uint ShexFourCC = 0x58454853;
	private const uint ShdrFourCC = 0x52444853;

	/// <summary>
	/// The result of a round trip.
	/// </summary>
	/// <param name="Hlsl">The decompiled source with the readable forms.</param>
	/// <param name="PlainHlsl">The decompiled source without them.</param>
	/// <param name="Vertex">The recompiled vertex program with the readable forms compared with the original.</param>
	/// <param name="Fragment">The recompiled fragment program with the readable forms compared with the original.</param>
	/// <param name="SameVertexProgram">Whether the readable source compiles to the same vertex program as the source without
	/// the readable forms or as the original, see <see cref="AreEquivalent"/>.</param>
	/// <param name="SameFragmentProgram">The same for the fragment program.</param>
	/// <param name="SameVertexValues">Whether the recompiled vertex programs with and without the readable forms compute the
	/// same value in every output component, see <see cref="ComputeSameValues"/>.</param>
	/// <param name="SameFragmentValues">The same for the fragment programs.</param>
	/// <param name="ComparedComponents">The number of output components whose values were compared in both stages.</param>
	public sealed record class Result(string Hlsl, string PlainHlsl, ProgramMatch Vertex, ProgramMatch Fragment, bool SameVertexProgram, bool SameFragmentProgram,
		bool SameVertexValues, bool SameFragmentValues, int ComparedComponents);

	/// <summary>
	/// Runs the round trip for a source with the entry points <c>vert</c> and <c>frag</c>.
	/// </summary>
	public static Result Run(string source, string profileSuffix = "5_0")
	{
		Skip.Unless(D3DShaderCompiler.IsAvailable, ShaderRoundTrip.Requirement);
		DxbcContainer vertex = ShaderRoundTrip.Compile(source, "vert", $"vs_{profileSuffix}");
		DxbcContainer fragment = ShaderRoundTrip.Compile(source, "frag", $"ps_{profileSuffix}");
		string hlsl = Write(vertex, fragment, true, out ShaderParameters vertexParameters, out ShaderParameters fragmentParameters);
		string plainHlsl = Write(vertex, fragment, false, out _, out _);

		DxbcContainer readableVertex = ShaderRoundTrip.Compile(hlsl, "vert", $"vs_{profileSuffix}");
		DxbcContainer readableFragment = ShaderRoundTrip.Compile(hlsl, "frag", $"ps_{profileSuffix}");
		DxbcContainer plainVertex = ShaderRoundTrip.Compile(plainHlsl, "vert", $"vs_{profileSuffix}");
		DxbcContainer plainFragment = ShaderRoundTrip.Compile(plainHlsl, "frag", $"ps_{profileSuffix}");
		bool sameVertexValues = ComputeSameValues(readableVertex, plainVertex, out int vertexComponents);
		bool sameFragmentValues = ComputeSameValues(readableFragment, plainFragment, out int fragmentComponents);
		return new Result(
			hlsl,
			plainHlsl,
			ProgramComparer.Compare(vertex, readableVertex, vertexParameters),
			ProgramComparer.Compare(fragment, readableFragment, fragmentParameters),
			AreEquivalent(readableVertex, plainVertex) || AreEquivalent(readableVertex, vertex),
			AreEquivalent(readableFragment, plainFragment) || AreEquivalent(readableFragment, fragment),
			sameVertexValues,
			sameFragmentValues,
			vertexComponents + fragmentComponents);
	}

	/// <summary>
	/// Whether two programs with the same inputs and outputs compute the same value in every output component, as far as
	/// symbolic evaluation follows them.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <see cref="AreEquivalent"/> compares operations without their registers and components, so a program that reads or
	/// writes the wrong component compares equal. This evaluates each output component of both programs as an expression
	/// of the input components (<see cref="ProgramInterpreter"/>) with one <see cref="SgExpressionFactory"/>, which keeps
	/// one node per value, and requires the same node for each component.
	/// </para>
	/// <para>
	/// The factory sorts the operands of sums and products and folds constants, so this does not see the order of
	/// floating-point operations, which <see cref="AreEquivalent"/> covers. Components computed in loops or with integer
	/// arithmetic evaluate to unknown values and are not compared.
	/// </para>
	/// </remarks>
	/// <param name="first">One program.</param>
	/// <param name="second">The other program.</param>
	/// <param name="compared">The number of output components compared.</param>
	public static bool ComputeSameValues(DxbcContainer first, DxbcContainer second, out int compared)
	{
		SgExpressionFactory factory = new();
		ProgramEvaluation a = Evaluate(first, factory);
		ProgramEvaluation b = Evaluate(second, factory);
		compared = 0;
		bool same = a.Discards.Count == b.Discards.Count;
		foreach (int register in a.Outputs.Keys.Union(b.Outputs.Keys))
		{
			SgExpression?[] left = a.Outputs.GetValueOrDefault(register) ?? [];
			SgExpression?[] right = b.Outputs.GetValueOrDefault(register) ?? [];
			for (int lane = 0; lane < Math.Max(left.Length, right.Length); lane++)
			{
				SgExpression? x = lane < left.Length ? left[lane] : null;
				SgExpression? y = lane < right.Length ? right[lane] : null;
				if (x is null || y is null)
				{
					same &= x is null && y is null;
					continue;
				}
				if (HasUnknown(x) || HasUnknown(y))
				{
					continue;
				}
				compared++;
				same &= ReferenceEquals(x, y);
			}
		}
		return same;
	}

	private static ProgramEvaluation Evaluate(DxbcContainer container, SgExpressionFactory factory)
	{
		ShaderParameters parameters = ShaderRoundTrip.CreateParameters(container);
		DirectXProgramToUsil converter = new(container);
		converter.Convert();
		new UsilResourceMetadder().Run(converter.Shader, parameters);
		return ProgramInterpreter.Evaluate(converter.Shader, parameters, factory,
			(register, lane) => factory.Source(new SgSource(SgSourceKind.Interpolator, $"v{register}", lane)), new HashSet<string>(StringComparer.Ordinal));
	}

	private static bool HasUnknown(SgExpression expression)
	{
		HashSet<SgExpression> seen = new(ReferenceEqualityComparer.Instance);
		Stack<SgExpression> pending = new();
		pending.Push(expression);
		while (pending.Count > 0)
		{
			SgExpression node = pending.Pop();
			if (!seen.Add(node))
			{
				continue;
			}
			if (node.Op == SgOp.Unknown)
			{
				return true;
			}
			foreach (SgExpression child in node.Children)
			{
				pending.Push(child);
			}
		}
		return false;
	}

	/// <summary>
	/// Whether two programs have the same instructions: the same operations, each as often, in the same order or in an
	/// order the compiler chose differently for independent statements, with the operands of a commutative operation in
	/// either order (<c>mul r0, r1, r2</c> computes exactly what <c>mul r0, r2, r1</c> does).
	/// </summary>
	/// <remarks>
	/// The compiler allocates registers and orders independent statements from the order of the source, so a call that
	/// evaluates its arguments in another order than the expanded form compiles to the same instructions with other
	/// registers. Instructions are therefore compared by operation and modifiers, not by register.
	/// </remarks>
	public static bool AreEquivalent(DxbcContainer first, DxbcContainer second)
	{
		if (GetProgram(first).AsSpan().SequenceEqual(GetProgram(second)))
		{
			return true;
		}
		List<string> a = [.. first.Program.Instructions.Select(Shape).Order(StringComparer.Ordinal)];
		List<string> b = [.. second.Program.Instructions.Select(Shape).Order(StringComparer.Ordinal)];
		return a.SequenceEqual(b, StringComparer.Ordinal);
	}

	/// <summary>
	/// Whether two programs have exactly the same instructions in the same order, up to the operand order of commutative
	/// operations.
	/// </summary>
	public static bool AreIdentical(DxbcContainer first, DxbcContainer second)
	{
		if (GetProgram(first).AsSpan().SequenceEqual(GetProgram(second)))
		{
			return true;
		}
		List<string> a = [.. first.Program.Instructions.Select(Canonical)];
		List<string> b = [.. second.Program.Instructions.Select(Canonical)];
		return a.SequenceEqual(b, StringComparer.Ordinal);
	}

	/// <summary>
	/// An instruction without its registers: the operation, saturate, and for each operand its kind, component count and
	/// modifiers, with immediates and constant buffer elements as they are.
	/// </summary>
	private static string Shape(ShdrInstruction instruction)
	{
		// The lanes of an immediate that an instruction uses follow its destination components, which depend on the registers.
		int[] written = instruction.Operands.Count > 0 && instruction.Operands[0].Swizzle.Length > 0 ? instruction.Operands[0].Swizzle : [0, 1, 2, 3];
		IEnumerable<string> operands = instruction.Operands.Select(o => o.Type switch
		{
			Operand.Immediate32 when o.ImmediateBits.Length == 4 => $"l({string.Join(", ", written.Select(c => o.ImmediateBits[c & 3]).Order().Select(b => $"0x{b:X8}"))})",
			Operand.ConstantBuffer or Operand.ImmediateConstantBuffer when o.Swizzle.Length == 4 =>
				$"{(o.Negate ? "-" : string.Empty)}{(o.Absolute ? "|" : string.Empty)}{o.Type}[{string.Join(",", o.IndexValues)}].{string.Concat(written.Select(c => "xyzw"[o.Swizzle[c & 3] & 3]).Order())}",
			Operand.Immediate32 or Operand.ConstantBuffer or Operand.ImmediateConstantBuffer => o.ToString(),
			_ => $"{(o.Negate ? "-" : string.Empty)}{(o.Absolute ? "|" : string.Empty)}{o.Type}",
		});
		return $"{(instruction.Saturate ? "sat " : string.Empty)}{instruction.Opcode} {string.Join(", ", operands)}";
	}

	private static string Canonical(ShdrInstruction instruction)
	{
		List<string> operands = [.. instruction.Operands.Select(o => o.ToString())];
		(int first, int count) = instruction.Opcode switch
		{
			Opcode.add or Opcode.mul or Opcode.min or Opcode.max or Opcode.dp2 or Opcode.dp3 or Opcode.dp4 or Opcode.and or Opcode.or
				or Opcode.xor or Opcode.eq or Opcode.ne or Opcode.iadd or Opcode.ieq or Opcode.ine or Opcode.imax or Opcode.imin
				or Opcode.umax or Opcode.umin or Opcode.mad or Opcode.imad or Opcode.umad => (1, 2),
			Opcode.imul or Opcode.umul => (2, 2),
			_ => (0, 0),
		};
		if (count == 2 && operands.Count >= first + count)
		{
			operands.Sort(first, count, StringComparer.Ordinal);
		}
		return $"{(instruction.Saturate ? "sat " : string.Empty)}{instruction.Opcode} {string.Join(", ", operands)}";
	}

	/// <summary>
	/// Converts a program to USIL with or without the readable forms.
	/// </summary>
	public static UShaderProgram Convert(DxbcContainer container, ShaderParameters parameters, bool readableForms)
	{
		DirectXProgramToUsil converter = new(container);
		converter.Convert();
		UsilOptimizerApplier.Apply(converter.Shader, parameters, readableForms);
		return converter.Shader;
	}

	/// <summary>
	/// The program chunk of a container: the instruction tokens.
	/// </summary>
	public static byte[] GetProgram(DxbcContainer container)
	{
		return container.Chunks.First(c => c.FourCC is ShexFourCC or ShdrFourCC).Data;
	}

	private static string Write(DxbcContainer vertex, DxbcContainer fragment, bool readableForms, out ShaderParameters vertexParameters, out ShaderParameters fragmentParameters)
	{
		vertexParameters = ShaderRoundTrip.CreateParameters(vertex);
		fragmentParameters = ShaderRoundTrip.CreateParameters(fragment);
		UShaderProgram vertexProgram = Convert(vertex, vertexParameters, readableForms);
		UShaderProgram fragmentProgram = Convert(fragment, fragmentParameters, readableForms);
		return ShaderRoundTrip.Write(vertexProgram, vertexParameters, fragmentProgram, fragmentParameters);
	}
}
