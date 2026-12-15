using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.ShaderDecompiler.Usil.Metadders;
using AssetRipper.ShaderDecompiler.Validation;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;

namespace AssetRipper.Export.Tests.ShaderDecompiler;

/// <summary>
/// Tests for reads from arrays of structs, such as the per-instance properties of instanced constant buffers, whose
/// swizzle selects several members at once.
/// </summary>
/// <remarks>
/// Visual Effect Graph outputs and instanced UI shaders read two per-instance floats with one swizzle (<c>cb2[r0.y].yx</c>).
/// Such a read used to keep its register form, which does not compile because the buffer is declared with member names.
/// </remarks>
internal class InstancedStructReadTests
{
	[Test]
	public async Task ReadSpanningTwoStructMembersNamesEachMember()
	{
		ShaderParameters parameters = CreateInstancedParameters();
		UsilOperand read = ConstantBufferRead(3, 0, [3, 1]);
		read.ArrayRelative = TempRegister(0);

		string text = Run(read, parameters);

		await Assert.That(text).IsEqualTo("float2(PropsArray[asuint(tmp0.x)]._Blocked, PropsArray[asuint(tmp0.x)]._Muted)");
	}

	[Test]
	public async Task ReadSpanningStructMembersKeepsRunsOfOneMember()
	{
		// Lanes y and z read _Muted and _Wardrobe, lane w reads _Blocked, and the constant element 1 adds to the dynamic index.
		ShaderParameters parameters = CreateInstancedParameters(("PropsArray._Talk", 0), ("PropsArray._Muted", 4), ("PropsArray._Wardrobe", 8), ("PropsArray._Blocked", 12));
		UsilOperand read = ConstantBufferRead(3, 1, [1, 2, 3]);
		read.ArrayRelative = TempRegister(0);

		string text = Run(read, parameters);

		await Assert.That(text).IsEqualTo("float3(PropsArray[asuint(tmp0.x) + 1]._Muted, PropsArray[asuint(tmp0.x) + 1]._Wardrobe, PropsArray[asuint(tmp0.x) + 1]._Blocked)");
	}

	[Test]
	public async Task StructSmallerThanARegisterStridesWholeRegisters()
	{
		// A struct of 24 bytes takes two registers per element: register 3 is element 1 at byte 16, member _Speed.
		StructParameter structParameter = new("DataArray", 0, 4, 24,
		[
			new ConstantBufferParameter("DataArray._Color", ShaderParamType.Float, 1, 4, false, 0, 0),
			new ConstantBufferParameter("DataArray._Speed", ShaderParamType.Float, 1, 2, false, 0, 16),
		]);
		ShaderParameters parameters = new();
		parameters.ConstantBuffers.Add(new ConstantBuffer("UnityInstancing_Data", 128, false, [], [structParameter]));
		parameters.ConstantBufferBindings.Add(new BufferBinding("UnityInstancing_Data", 2, 0));

		string text = Run(ConstantBufferRead(2, 3, [0, 1]), parameters);

		await Assert.That(text).IsEqualTo("DataArray[1]._Speed");
	}

	[Test]
	public async Task InstancedReadOfTwoMembersRoundTrips()
	{
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run("""
			struct PropsArray_Type { float _Talk; float _Muted; float _Wardrobe; float _Blocked; };
			cbuffer UnityInstancing_Props { PropsArray_Type PropsArray[2]; };
			struct v2f { float4 pos : SV_POSITION; float2 v : TEXCOORD0; };
			v2f vert(float4 p : POSITION, uint id : SV_InstanceID)
			{
				v2f o;
				o.pos = p;
				o.v = float2(PropsArray[id]._Blocked, PropsArray[id]._Muted) * p.xy;
				return o;
			}
			float4 frag(v2f i) : SV_Target { return i.v.xyxy; }
			""", adjustParameters: UseInstancedStruct);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).DoesNotContain("cb0[");
			await Assert.That(result.Hlsl).Contains("._Blocked, PropsArray[");
			await AssertSameProgram(result.Vertex, result.Hlsl);
		}
	}

	[Test]
	public async Task InstancedIntegerReadOfTwoMembersRoundTrips()
	{
		// The Visual Effect Graph pattern: two per-instance floats holding integer bits, read together and shifted.
		ShaderRoundTrip.Result result = ShaderRoundTrip.Run("""
			struct PerInstanceArray_Type { float _InstanceIndex; float _InstanceActiveIndex; };
			cbuffer UnityInstancing_PerInstance { PerInstanceArray_Type PerInstanceArray[2]; };
			struct v2f { float4 pos : SV_POSITION; nointerpolation uint2 v : TEXCOORD0; };
			v2f vert(float4 p : POSITION, uint id : SV_InstanceID)
			{
				v2f o;
				o.pos = p;
				int2 bits = asint(float2(PerInstanceArray[id]._InstanceActiveIndex, PerInstanceArray[id]._InstanceIndex));
				o.v = uint2(bits << int2(13, 4));
				return o;
			}
			float4 frag(v2f i) : SV_Target { return float4(i.v, 0, 1); }
			""", adjustParameters: UsePerInstanceStruct);

		using (Assert.Multiple())
		{
			await Assert.That(result.Hlsl).DoesNotContain("cb0[");
			await AssertSameProgram(result.Vertex, result.Hlsl);
		}
	}

	private static ShaderParameters CreateInstancedParameters(params (string Name, int Offset)[] members)
	{
		if (members.Length == 0)
		{
			// Unity records only the members a program uses.
			members = [("PropsArray._Muted", 4), ("PropsArray._Blocked", 12)];
		}
		ShaderParameters parameters = new();
		parameters.ConstantBuffers.Add(CreateStructBuffer("UnityInstancing_Props", "PropsArray", 2, 16, members));
		parameters.ConstantBufferBindings.Add(new BufferBinding("UnityInstancing_Props", 3, 0));
		return parameters;
	}

	private static ConstantBuffer CreateStructBuffer(string bufferName, string structName, int arraySize, int structSize, (string Name, int Offset)[] members)
	{
		List<ConstantBufferParameter> parameters = [];
		foreach ((string name, int offset) in members)
		{
			parameters.Add(new ConstantBufferParameter(name, ShaderParamType.Float, 1, 1, false, 0, offset));
		}
		StructParameter structParameter = new(structName, 0, arraySize, structSize, parameters);
		return new ConstantBuffer(bufferName, arraySize * structSize, false, [], [structParameter]);
	}

	private static void UseInstancedStruct(ShaderParameters parameters)
	{
		ReplaceBuffer(parameters, CreateStructBuffer("UnityInstancing_Props", "PropsArray", 2, 16, [("PropsArray._Muted", 4), ("PropsArray._Blocked", 12)]));
	}

	private static void UsePerInstanceStruct(ShaderParameters parameters)
	{
		ReplaceBuffer(parameters, CreateStructBuffer("UnityInstancing_PerInstance", "PerInstanceArray", 2, 16, [("PerInstanceArray._InstanceIndex", 0), ("PerInstanceArray._InstanceActiveIndex", 4)]));
	}

	/// <summary>
	/// Replaces the buffer that the rebuilt metadata describes as one plain parameter with Unity's struct description.
	/// </summary>
	private static void ReplaceBuffer(ShaderParameters parameters, ConstantBuffer buffer)
	{
		int index = parameters.ConstantBuffers.FindIndex(b => string.Equals(b.Name, buffer.Name, StringComparison.Ordinal));
		if (index >= 0)
		{
			parameters.ConstantBuffers[index] = buffer;
		}
	}

	private static UsilOperand TempRegister(int component)
	{
		UsilOperand operand = new();
		operand.OperandType = UsilOperandType.TempRegister;
		operand.Mask = [component];
		return operand;
	}

	private static UsilOperand ConstantBufferRead(int register, int index, int[] mask)
	{
		UsilOperand operand = new();
		operand.OperandType = UsilOperandType.ConstantBuffer;
		operand.RegisterIndex = register;
		operand.ArrayIndex = index;
		operand.Mask = mask;
		return operand;
	}

	private static string Run(UsilOperand operand, ShaderParameters parameters)
	{
		UShaderProgram program = new();
		UsilInstruction instruction = new();
		instruction.InstructionType = UsilInstructionType.Move;
		instruction.SrcOperands.Add(operand);
		program.Instructions.Add(instruction);
		new UsilCBufferMetadder().Run(program, parameters);
		return instruction.SrcOperands[0].ToString();
	}

	private static async Task AssertSameProgram(ProgramMatch match, string hlsl)
	{
		await Assert.That(match.InterfaceMatches).IsTrue().Because($"{string.Join("; ", match.Mismatches)}\n{hlsl}");
		await Assert.That(match.OpcodeSimilarity).IsEqualTo(1.0).Because($"{string.Join(", ", match.OpcodeDifferences.Select(p => $"{p.Key} {p.Value}"))}\n{hlsl}");
		await Assert.That(match.RecompiledInstructionCount).IsEqualTo(match.OriginalInstructionCount);
	}
}
