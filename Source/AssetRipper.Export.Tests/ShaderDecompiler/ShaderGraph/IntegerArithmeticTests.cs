using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.ShaderGraph.Expressions;
using AssetRipper.ShaderDecompiler.ShaderGraph.Graph;
using AssetRipper.ShaderDecompiler.ShaderGraph.Properties;
using AssetRipper.ShaderDecompiler.ShaderGraph.Target;
using AssetRipper.ShaderDecompiler.Usil;
using System.Text;

namespace AssetRipper.Export.Tests.ShaderDecompiler.ShaderGraph;

/// <summary>
/// Tests for integer arithmetic in the Shader Graph reconstruction: the interpreter follows integer instructions instead of
/// giving up on them, and the Custom Function code written for them computes exactly what the compiled program computed.
/// </summary>
/// <remarks>
/// The round trips compile a program, write its output as Custom Function code, compile that code in a program with the same
/// inputs and evaluate both with one factory: the code is exact when both evaluate to the same interned expression.
/// </remarks>
internal class IntegerArithmeticTests
{
	/// <summary>
	/// The hash Shader Graph 17's Gradient Noise, Simple Noise and Voronoi nodes use (<c>Hash_Tchou_2_1_uint</c>), turned into
	/// a float the way the nodes do.
	/// </summary>
	private const string HashSource = """
		cbuffer UnityPerMaterial
		{
			float _Scale;
		};
		float4 frag(float4 position : SV_POSITION, float4 uv : TEXCOORD0) : SV_Target
		{
			uint2 v = (uint2)(int2)round(uv.xy * _Scale);
			v.y ^= 1103515245U;
			v.x += v.y;
			v.x *= v.y;
			v.x ^= v.x >> 5u;
			v.x *= 0x27d4eb2dU;
			return float4((v.x >> 8) * (1.0 / float(0x00ffffff)), 0, 0, 1);
		}
		""";

	[Test]
	public async Task IntegerHashIsFollowedInsteadOfBecomingUnknown()
	{
		SgExpressionFactory factory = new();
		SgExpression[] target = GraphTestPrograms.Target(GraphTestPrograms.Evaluate(HashSource, "frag", "ps_5_0", factory));
		List<SgExpression> nodes = SgExpressionQueries.Nodes([target[0]]);

		using (Assert.Multiple())
		{
			await Assert.That(nodes.Any(n => n.Op == SgOp.Unknown)).IsFalse();
			await Assert.That(nodes.Any(n => n.Op == SgOp.FloatToInt)).IsTrue();
			await Assert.That(nodes.Any(n => n.Op == SgOp.BitXor)).IsTrue();
			await Assert.That(nodes.Any(n => n.Op == SgOp.IntegerMultiply)).IsTrue();
			await Assert.That(nodes.Any(n => n.Op == SgOp.ShiftRightLogical)).IsTrue();
			await Assert.That(nodes.Any(n => n.Op == SgOp.UIntToFloat)).IsTrue();
		}
	}

	[Test]
	public async Task IntegerHashCodeComputesTheSameValue()
	{
		(SgExpression[] original, SgExpression[] recompiled, string code) = RoundTrip(HashSource, "float _Scale;", [("_Scale", GraphPropertyType.Float)]);

		using (Assert.Multiple())
		{
			await Assert.That(recompiled[0]).IsSameReferenceAs(original[0]).Because(code);
			await Assert.That(code).Contains("asuint(int(round(");
			await Assert.That(code).Contains("0x27D4EB2Du");
		}
	}

	[Test]
	public async Task SignedShiftsMinimaAndComparisonsKeepTheirSign()
	{
		const string Source = """
			cbuffer UnityPerMaterial
			{
				float _Scale;
			};
			float4 frag(float4 position : SV_POSITION, float4 uv : TEXCOORD0) : SV_Target
			{
				int a = (int)(uv.x * _Scale) - 7;
				uint b = (uint)(uv.y * _Scale);
				int shifted = a >> 2;
				int smallest = min(a, -3);
				uint largest = max(b, 9u);
				float signedTest = a < -1 ? 1.0 : 0.25;
				float unsignedTest = b < 5u ? 0.5 : 2.0;
				return float4(float(shifted) + signedTest, float(smallest), float(largest) * unsignedTest, float(b % 3u));
			}
			""";
		(SgExpression[] original, SgExpression[] recompiled, string code) = RoundTrip(Source, "float _Scale;", [("_Scale", GraphPropertyType.Float)]);
		List<SgExpression> nodes = SgExpressionQueries.Nodes(original);

		using (Assert.Multiple())
		{
			await Assert.That(nodes.Any(n => n.Op == SgOp.Unknown)).IsFalse();
			await Assert.That(nodes.Any(n => n.Op == SgOp.ShiftRightArithmetic)).IsTrue();
			await Assert.That(nodes.Any(n => n.Op == SgOp.IntegerMinimum)).IsTrue();
			await Assert.That(nodes.Any(n => n.Op == SgOp.UnsignedMaximum)).IsTrue();
			await Assert.That(nodes.Any(n => n.Op == SgOp.Compare && n.IsIntegerComparison && n.IsUnsignedComparison)).IsTrue();
			await Assert.That(nodes.Any(n => n.Op == SgOp.Compare && n.IsIntegerComparison && !n.IsUnsignedComparison && n.Relation == SgCompare.Less)).IsTrue();
			for (int lane = 0; lane < 4; lane++)
			{
				await Assert.That(recompiled[lane]).IsSameReferenceAs(original[lane]).Because(code);
			}
		}
	}

	[Test]
	public async Task BitFieldsAndBitwiseOperationsComputeTheSameValue()
	{
		const string Source = """
			cbuffer UnityPerMaterial
			{
				float _Scale;
			};
			float4 frag(float4 position : SV_POSITION, float4 uv : TEXCOORD0) : SV_Target
			{
				uint packed = (uint)(uv.x * _Scale);
				uint low = packed & 255u;
				uint middle = (packed >> 8) & 15u;
				int field = ((int)(packed << 4)) >> 28;
				uint merged = (packed & ~0xF0u) | ((low << 4) & 0xF0u);
				return float4(float(low) / 255.0, float(middle), float(field), asfloat(merged ^ 0x80000000u));
			}
			""";
		(SgExpression[] original, SgExpression[] recompiled, string code) = RoundTrip(Source, "float _Scale;", [("_Scale", GraphPropertyType.Float)]);

		using (Assert.Multiple())
		{
			await Assert.That(SgExpressionQueries.Nodes(original).Any(n => n.Op == SgOp.Unknown)).IsFalse();
			for (int lane = 0; lane < 4; lane++)
			{
				await Assert.That(recompiled[lane]).IsSameReferenceAs(original[lane]).Because(code);
			}
		}
	}

	[Test]
	public async Task ComparisonMasksMultipliedAsIntegersComputeTheSameValue()
	{
		// FXC turns each comparison into "and mask, l(1)" and multiplies the results with imul; a select of 1 and 0 written as
		// floats would be "c ? asfloat(1u) : 0.0", whose denormal literal compilers fold to 0.
		const string Source = """
			cbuffer UnityPerMaterial
			{
				float _Scale;
			};
			float4 frag(float4 position : SV_POSITION, float4 uv : TEXCOORD0) : SV_Target
			{
				float v = uv.x * _Scale;
				int a = (80.0 >= v) ? 1 : 0;
				int b = (v >= 70.0) ? 1 : 0;
				return float4(float(a * b), 0, 0, 1);
			}
			""";
		(SgExpression[] original, SgExpression[] recompiled, string code) = RoundTrip(Source, "float _Scale;", [("_Scale", GraphPropertyType.Float)]);
		List<SgExpression> nodes = SgExpressionQueries.Nodes(original);

		using (Assert.Multiple())
		{
			await Assert.That(nodes.Any(n => n.Op == SgOp.IntegerMultiply)).IsTrue();
			await Assert.That(nodes.Any(n => n.Op == SgOp.Select && n.Children[1].Op == SgOp.IntegerConstant)).IsTrue();
			await Assert.That(recompiled[0]).IsSameReferenceAs(original[0]).Because(code);
			await Assert.That(code).DoesNotContain("asfloat(1u)");
		}
	}

	[Test]
	public async Task SelectedIntegersAndSignMasksKeepTheirBits()
	{
		// The sign mask 0x80000000 is a typeless movc operand, which the converter reads as the float -0.
		const string Source = """
			cbuffer UnityPerMaterial
			{
				float _Scale;
			};
			float4 frag(float4 position : SV_POSITION, float4 uv : TEXCOORD0) : SV_Target
			{
				float x = uv.x * _Scale;
				int i = (int)x;
				int j = (int)(uv.y * _Scale);
				uint sign = (uv.y > 0.5) ? 0x80000000u : 0u;
				uint flip = (uv.y > 0.25) ? 0x80000000u : 1u;
				uint five = (i < j) ? 5u : 0u;
				return float4(asfloat(asuint(x) ^ sign), asfloat(asuint(x) ^ flip), float(five ^ (uint)(5 - i)), 1);
			}
			""";
		(SgExpression[] original, SgExpression[] recompiled, string code) = RoundTrip(Source, "float _Scale;", [("_Scale", GraphPropertyType.Float)]);
		List<SgExpression> nodes = SgExpressionQueries.Nodes(original);

		using (Assert.Multiple())
		{
			await Assert.That(nodes.Any(n => n.Op == SgOp.Unknown)).IsFalse();
			await Assert.That(nodes.Any(n => n.Op == SgOp.Select
				&& n.Children.Any(c => c.Op == SgOp.IntegerConstant && c.Bits == 1)
				&& n.Children.Any(c => c.Op == SgOp.IntegerConstant && c.Bits == 0x80000000u))).IsTrue().Because("the selection of the sign mask and 1 keeps the sign bit");
			await Assert.That(SgExpressionQueries.Nodes([original[0]]).Any(n => n.Op == SgOp.IntegerConstant && n.Bits == 0x80000000u)).IsTrue()
				.Because($"the sign mask selected by 'and' is flipped into the value: {original[0]}");
			for (int lane = 0; lane < 3; lane++)
			{
				await Assert.That(recompiled[lane]).IsSameReferenceAs(original[lane]).Because(code);
			}
			await Assert.That(code).DoesNotContain("asfloat(0x80000000u)");
			await Assert.That(code).DoesNotContain("asfloat(5u)");
		}
	}

	[Test]
	public async Task MovedNegativeZeroKeepsItsBitsForIntegersAndIsZeroForFloats()
	{
		// FXC folds a -0 that only float operations read, so the program is built by hand: typeless moves of l(-0.0), which the
		// converter reads as a float immediate, as compiled shaders contain them.
		SgExpressionFactory factory = new();
		SgExpression input = factory.Source(new SgSource(SgSourceKind.Property, "_Value", 0));
		UShaderProgram program = new();
		program.Outputs.Add(new UsilInputOutput("float4", "target", "SV_Target", 0, 0xF, true, UsilValueKind.Float, "SV_Target", 0, 0));
		program.Instructions.Add(Instruction(UsilInstructionType.Move, Register(UsilOperandType.TempRegister, 0), new UsilOperand(-0.0f)));
		program.Instructions.Add(Instruction(UsilInstructionType.Xor, Register(UsilOperandType.OutputRegister, 0), Register(UsilOperandType.TempRegister, 0), Register(UsilOperandType.InputRegister, 0)));
		program.Instructions.Add(Instruction(UsilInstructionType.Move, Register(UsilOperandType.OutputRegister, 1), Register(UsilOperandType.TempRegister, 0)));
		program.Instructions.Add(Instruction(UsilInstructionType.Add, Register(UsilOperandType.OutputRegister, 2), Register(UsilOperandType.TempRegister, 0), Register(UsilOperandType.InputRegister, 0)));
		program.Instructions.Add(Instruction(UsilInstructionType.MoveConditional, Register(UsilOperandType.OutputRegister, 3),
			Register(UsilOperandType.InputRegister, 0), new UsilOperand(-0.0f), Register(UsilOperandType.InputRegister, 0)));

		ProgramEvaluation evaluation = ProgramInterpreter.Evaluate(program, new ShaderParameters(), factory, (register, lane) => input, new HashSet<string>(StringComparer.Ordinal));
		SgExpression[] target = GraphTestPrograms.Target(evaluation);

		using (Assert.Multiple())
		{
			await Assert.That(target[0].Op).IsEqualTo(SgOp.BitXor).Because(target[0].ToString());
			await Assert.That(target[0].Children.Any(c => c.Op == SgOp.IntegerConstant && c.Bits == 0x80000000u)).IsTrue().Because("xor reads the sign bit");
			await Assert.That(target[1].Op).IsEqualTo(SgOp.Constant).Because(target[1].ToString());
			await Assert.That(target[1].IsConstant(0)).IsTrue();
			await Assert.That(target[2]).IsSameReferenceAs(input).Because(target[2].ToString());
			await Assert.That(target[3].Op).IsEqualTo(SgOp.Select).Because(target[3].ToString());
			await Assert.That(SgExpressionQueries.Nodes([target[3]]).Any(n => n.Op == SgOp.IntegerConstant)).IsFalse().Because(target[3].ToString());
		}
	}

	/// <summary>
	/// A register operand that reads or writes one component, as an instruction lane.
	/// </summary>
	private static UsilOperand Register(UsilOperandType type, int component)
	{
		UsilOperand operand = new();
		operand.OperandType = type;
		operand.RegisterIndex = 0;
		operand.Mask = [component];
		return operand;
	}

	private static UsilInstruction Instruction(UsilInstructionType type, UsilOperand destination, params UsilOperand[] sources)
	{
		UsilInstruction instruction = new();
		instruction.InstructionType = type;
		instruction.DestOperand = destination;
		instruction.SrcOperands = [.. sources];
		return instruction;
	}

	[Test]
	public async Task FrontFaceMaskSelectsLikeTheIsFrontFaceBoolean()
	{
		// FXC writes "front ? 1.0 : 0.0" as "and r0.x, vFace, l(1.0)": the face mask has all bits set or none.
		SgExpressionFactory factory = new();
		ProgramEvaluation evaluation = GraphTestPrograms.Evaluate("""
			cbuffer UnityPerMaterial
			{
				float _Strength;
			};
			float4 frag(float4 position : SV_POSITION, float4 uv : TEXCOORD0, bool front : SV_IsFrontFace) : SV_Target
			{
				return float4(front ? 1.0 : 0.0, front ? _Strength : 0.0, uv.x, 1);
			}
			""", "frag", "ps_5_0", factory, new() { ["SV_ISFRONTFACE"] = SgSource.FrontFace });
		SgExpression[] target = GraphTestPrograms.Target(evaluation);
		GraphDocument document = new("Tests/FrontFaceMask", "Tests", new GraphTargetSettings());
		document.Properties.Add(new GraphProperty("_Strength", "Strength", GraphPropertyType.Float));
		Vectorizer vectorizer = new(factory);
		NodeConverter converter = new(document, vectorizer);
		VectorExpression mask = vectorizer.Vectorize(target[..1]);
		VectorExpression strength = vectorizer.Vectorize(target[1..2]);

		using (Assert.Multiple())
		{
			await Assert.That(target[0].Op).IsEqualTo(SgOp.Select);
			await Assert.That(target[0].Children[2].IsConstant(0)).IsTrue();
			await Assert.That(SgExpressionQueries.Nodes([target[0], target[1]]).Any(n => n.Op == SgOp.BitAnd)).IsFalse();
			await Assert.That(converter.CanConvert(mask)).IsTrue();
			await Assert.That(converter.CanConvert(strength)).IsTrue();
		}
	}

	[Test]
	public async Task FrontFaceTestIsTheIsFrontFaceBoolean()
	{
		SgExpressionFactory factory = new();
		ProgramEvaluation evaluation = GraphTestPrograms.Evaluate("""
			cbuffer UnityPerMaterial
			{
				float4 _Front;
				float4 _Back;
			};
			float4 frag(float4 position : SV_POSITION, float4 uv : TEXCOORD0, bool front : SV_IsFrontFace) : SV_Target
			{
				return float4(front ? _Front.rgb : _Back.rgb * uv.x, 1);
			}
			""", "frag", "ps_5_0", factory, new() { ["SV_ISFRONTFACE"] = SgSource.FrontFace });
		SgExpression[] target = GraphTestPrograms.Target(evaluation);
		GraphDocument document = new("Tests/FrontFace", "Tests", new GraphTargetSettings());
		document.Properties.Add(new GraphProperty("_Front", "Front", GraphPropertyType.Color));
		document.Properties.Add(new GraphProperty("_Back", "Back", GraphPropertyType.Color));
		Vectorizer vectorizer = new(factory);
		NodeConverter converter = new(document, vectorizer);
		VectorExpression color = vectorizer.Vectorize(target[..3]);
		CustomFunctionBuilder function = new(converter, document, "FrontFace", false);
		function.AddOutput(color, "Out");
		function.Finish([]);

		using (Assert.Multiple())
		{
			await Assert.That(converter.CanConvert(color)).IsTrue();
			await Assert.That(function.Body).Contains("(FrontFace ? ");
			await Assert.That(function.Body).DoesNotContain("asuint(FrontFace)");
		}
	}

	[Test]
	public async Task SmallIntegerImmediatesKeepTheirBits()
	{
		SgExpressionFactory factory = new();
		SgExpression negativeZero = factory.IntegerConstant(0x80000000u);
		SgExpression zero = factory.IntegerConstant(0);
		SgExpression folded = factory.Integer(SgOp.IntegerAdd, factory.IntegerConstant(0xFFFFFFFFu), factory.IntegerConstant(3));
		SgExpression shifted = factory.Integer(SgOp.ShiftLeft, factory.IntegerConstant(1), factory.IntegerConstant(33));
		SgExpression converted = factory.Integer(SgOp.FloatToUInt, factory.Constant(-2.5f));

		using (Assert.Multiple())
		{
			await Assert.That(negativeZero).IsNotSameReferenceAs(zero);
			await Assert.That(negativeZero.IsInteger).IsTrue();
			await Assert.That(folded.Bits).IsEqualTo(2u);
			await Assert.That(shifted.Bits).IsEqualTo(2u).Because("shift amounts use their low five bits");
			await Assert.That(converted.Bits).IsEqualTo(0u).Because("ftou clamps negative values to 0");
			await Assert.That(SgIntegerOps.ExtractSigned(4, 28, 0xF0000000u)).IsEqualTo(0xFFFFFFFFu);
			await Assert.That(SgIntegerOps.ExtractUnsigned(8, 28, 0xF0000000u)).IsEqualTo(0xFu);
			await Assert.That(SgIntegerOps.Insert(4, 4, 0xAu, 0xFFFFFFFFu)).IsEqualTo(0xFFFFFFAFu);
		}
	}

	/// <summary>
	/// Evaluates <paramref name="source"/>, writes its output as Custom Function code, compiles that code with the same inputs and
	/// evaluates it with the same factory.
	/// </summary>
	/// <param name="source">A pixel shader <c>frag</c> with a TEXCOORD0 input and a float4 output.</param>
	/// <param name="members">The <c>UnityPerMaterial</c> members of the source, declared again in the recompiled program.</param>
	/// <param name="properties">The material properties the code may read.</param>
	private static (SgExpression[] Original, SgExpression[] Recompiled, string Code) RoundTrip(string source, string members, (string Name, GraphPropertyType Type)[] properties)
	{
		SgExpressionFactory factory = new();
		SgExpression[] original = GraphTestPrograms.Target(GraphTestPrograms.Evaluate(source, "frag", "ps_5_0", factory));

		GraphDocument document = new("Tests/Integers", "Tests", new GraphTargetSettings());
		foreach ((string name, GraphPropertyType type) in properties)
		{
			document.Properties.Add(new GraphProperty(name, name.TrimStart('_'), type));
		}
		Vectorizer vectorizer = new(factory);
		NodeConverter converter = new(document, vectorizer);
		CustomFunctionBuilder function = new(converter, document, "Integers", false);
		function.AddOutput(vectorizer.Vectorize(original), "Out");
		function.Finish([]);
		GraphNode node = document.Nodes.Single(n => n.TypeName.EndsWith("CustomFunctionNode", StringComparison.Ordinal));

		StringBuilder wrapper = new();
		wrapper.Append("cbuffer UnityPerMaterial\n{\n").Append(members).Append("\n};\n");
		wrapper.Append("float4 frag(float4 position : SV_POSITION, float4 uv : TEXCOORD0) : SV_Target\n{\n");
		foreach (GraphSlot slot in node.Slots.Where(s => !s.IsOutput))
		{
			wrapper.Append(slot.DisplayName == "UV0" ? "float4 UV0 = uv;\n" : $"float {slot.DisplayName} = _{slot.DisplayName};\n");
		}
		wrapper.Append("float4 Out;\n").Append(function.Body).Append("\nreturn Out;\n}\n");
		string code = wrapper.ToString();
		SgExpression[] recompiled = GraphTestPrograms.Target(GraphTestPrograms.Evaluate(code, "frag", "ps_5_0", factory));
		return (original, recompiled, code);
	}
}
