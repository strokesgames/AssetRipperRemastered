using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Usil;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Vulkan;

internal sealed partial class SpirvToUsil
{
	/// <summary>
	/// Declares the inputs and outputs of the entry point and their registers.
	/// </summary>
	/// <remarks>
	/// The vertex position output and the fragment position input come first, as in the programs FXC writes; locations follow
	/// in order, then the other built-ins.
	/// </remarks>
	private void DeclareInterface()
	{
		List<(uint Id, SpirvType Type, SpirvStorageClass Storage)> interfaceVariables = [];
		foreach (uint id in entryPoint.Interface)
		{
			if (!module.Definitions.TryGetValue(id, out SpirvInstruction? definition) || definition.Op != SpirvOp.Variable)
			{
				continue;
			}
			SpirvStorageClass storage = (SpirvStorageClass)definition[2];
			if (storage is SpirvStorageClass.Input or SpirvStorageClass.Output)
			{
				interfaceVariables.Add((id, module.GetType(module.GetType(definition[0]).ElementType), storage));
			}
		}

		bool vertex = entryPoint.Model == SpirvExecutionModel.Vertex;
		IEnumerable<(uint Id, SpirvType Type, SpirvStorageClass Storage)> ordered = interfaceVariables
			.OrderBy(v => GetInterfaceOrder(v.Id, v.Type))
			.ThenBy(v => module.GetDecorationValue(v.Id, SpirvDecoration.Location) ?? uint.MaxValue)
			.ThenBy(v => module.GetDecorationValue(v.Id, SpirvDecoration.Component) ?? 0);
		foreach ((uint id, SpirvType type, SpirvStorageClass storage) in ordered)
		{
			variables[id] = storage == SpirvStorageClass.Input
				? DeclareInput(id, type, vertex)
				: DeclareOutput(id, type, vertex);
		}
		if (!vertex && stageInterface.VertexOutputs.Count > 0)
		{
			AlignFragmentInputs();
		}
	}

	/// <summary>
	/// Makes the fragment inputs the vertex outputs, in the same order and with the same types, adding those the fragment
	/// stage does not read.
	/// </summary>
	/// <remarks>
	/// Direct3D links the stages by register: a pixel shader input must sit in the register the vertex shader writes it to.
	/// The compiler assigns registers in declaration order, so the fragment input struct has to declare everything the
	/// vertex output struct declares, starting with the position, even what the fragment program never reads. With the
	/// same members the HLSL writer gives both functions the same struct.
	/// </remarks>
	private void AlignFragmentInputs()
	{
		List<UsilInputOutput> ordered = [];
		UsilOperand position = GetFragmentPosition();
		ordered.Add(Program.Inputs.First(i => i.Register == position.RegisterIndex));
		foreach ((uint location, uint component, UsilValueKind valueKind, int count) in stageInterface.VertexOutputs)
		{
			(string name, int index) = stageInterface.Varyings.GetValueOrDefault((location, component), ("TEXCOORD", (int)location));
			UsilInputOutput? existing = Program.Inputs.FirstOrDefault(i => string.Equals(i.SemanticName, name, StringComparison.Ordinal) && i.SemanticIndex == index);
			if (existing is not null)
			{
				// Read with the vertex output's width, so that both structs declare the same type.
				UsilValueKind kind = existing.Kind;
				ordered.Add(existing with { Format = TypeName(kind, Math.Max(count, existing.ComponentCount)), Mask = (1 << Math.Max(count, existing.ComponentCount)) - 1 });
				continue;
			}
			int register = inputRegisterCount++;
			string semantic = index > 0 ? $"{name}{index.ToString(CultureInfo.InvariantCulture)}" : name;
			ordered.Add(new UsilInputOutput(TypeName(valueKind, count), semantic.ToLowerInvariant(), semantic, register, (1 << count) - 1, false, valueKind, name, index, 0));
		}
		foreach (UsilInputOutput input in Program.Inputs)
		{
			if (!ordered.Any(o => o.Register == input.Register))
			{
				ordered.Add(input);
			}
		}
		Program.Inputs.Clear();
		Program.Inputs.AddRange(ordered);
	}

	/// <summary>
	/// Sorts the positions first, then the locations, then other built-ins.
	/// </summary>
	private int GetInterfaceOrder(uint id, SpirvType type)
	{
		SpirvBuiltIn? builtIn = (SpirvBuiltIn?)module.GetDecorationValue(id, SpirvDecoration.BuiltIn);
		if (builtIn is SpirvBuiltIn.Position or SpirvBuiltIn.FragCoord || (type.Kind == SpirvTypeKind.Struct && IsPerVertexBlock(type)))
		{
			return 0;
		}
		return builtIn is null ? 1 : 2;
	}

	private bool IsPerVertexBlock(SpirvType type)
	{
		for (int i = 0; i < type.Members.Length; i++)
		{
			if (module.GetMemberDecorationValue(type.Id, i, SpirvDecoration.BuiltIn) is not null)
			{
				return true;
			}
		}
		return false;
	}

	private Variable DeclareInput(uint id, SpirvType type, bool vertexStage)
	{
		if (module.GetDecorationValue(id, SpirvDecoration.BuiltIn) is { } builtInValue)
		{
			SpirvBuiltIn builtIn = (SpirvBuiltIn)builtInValue;
			(string Semantic, int SystemValue, UsilValueKind Kind, int Count)? system = builtIn switch
			{
				SpirvBuiltIn.VertexIndex or SpirvBuiltIn.VertexId => ("SV_VertexID", 6, UsilValueKind.UInt, 1),
				SpirvBuiltIn.InstanceIndex or SpirvBuiltIn.InstanceId => ("SV_InstanceID", 8, UsilValueKind.UInt, 1),
				SpirvBuiltIn.FragCoord => ("SV_POSITION", 1, UsilValueKind.Float, 4),
				SpirvBuiltIn.FrontFacing => ("SV_IsFrontFace", 9, UsilValueKind.UInt, 1),
				SpirvBuiltIn.SampleId => ("SV_SampleIndex", 10, UsilValueKind.UInt, 1),
				SpirvBuiltIn.PrimitiveId => ("SV_PrimitiveID", 7, UsilValueKind.UInt, 1),
				SpirvBuiltIn.Layer => ("SV_RenderTargetArrayIndex", 4, UsilValueKind.UInt, 1),
				SpirvBuiltIn.ViewportIndex => ("SV_ViewportArrayIndex", 5, UsilValueKind.UInt, 1),
				_ => null,
			};
			if (system is { } info)
			{
				int register = inputRegisterCount++;
				Program.Inputs.Add(new UsilInputOutput(TypeName(info.Kind, info.Count), info.Semantic.ToLowerInvariant(), info.Semantic, register, (1 << info.Count) - 1, false, info.Kind, info.Semantic, 0, info.SystemValue));
				return new Variable { Kind = VariableKind.Input, Register = register, Type = type, ValueKind = info.Kind, BuiltIn = builtIn };
			}
			if (builtIn == SpirvBuiltIn.ViewIndex)
			{
				return new Variable { Kind = VariableKind.Constant, Type = type, ValueKind = UsilValueKind.UInt, ConstantValue = GetMultiviewViewId(), BuiltIn = builtIn };
			}
			if (builtIn is SpirvBuiltIn.BaseVertex or SpirvBuiltIn.BaseInstance or SpirvBuiltIn.DrawIndex)
			{
				// Direct3D 11 has no draw parameters: the vertex and instance ids it passes already leave out the base instance.
				Notes.Add($"The {builtIn} built-in has no Direct3D 11 equivalent and reads as 0.");
				return new Variable { Kind = VariableKind.Constant, Type = type, ValueKind = UsilValueKind.UInt, ConstantValue = Immediate([0], UsilValueKind.UInt), BuiltIn = builtIn };
			}
			Notes.Add($"The {builtIn} input built-in is not supported.");
			return new Variable { Kind = VariableKind.Unsupported, Type = type, BuiltIn = builtIn };
		}

		int count = GetComponentCount(type);
		uint? location = module.GetDecorationValue(id, SpirvDecoration.Location);
		if (count == 0 || location is null)
		{
			Notes.Add($"Input %{id} ({type.Kind}) is not supported.");
			return new Variable { Kind = VariableKind.Unsupported, Type = type };
		}
		uint component = module.GetDecorationValue(id, SpirvDecoration.Component) ?? 0;
		(string name, int index) = vertexStage
			? stageInterface.VertexInputs.GetValueOrDefault(location.Value, ("TEXCOORD", (int)location.Value))
			: stageInterface.Varyings.GetValueOrDefault((location.Value, component), ("TEXCOORD", (int)location.Value));
		UsilValueKind kind = GetKind(type);
		int inputRegister = inputRegisterCount++;
		string semantic = index > 0 ? $"{name}{index.ToString(CultureInfo.InvariantCulture)}" : name;
		Program.Inputs.Add(new UsilInputOutput(TypeName(kind, count), semantic.ToLowerInvariant(), semantic, inputRegister, (1 << count) - 1, false, kind, name, index, 0));
		if (!vertexStage)
		{
			string modifier = GetInterpolation(id);
			if (modifier.Length > 0)
			{
				Program.InputInterpolation[inputRegister] = modifier;
			}
		}
		return new Variable { Kind = VariableKind.Input, Register = inputRegister, Type = type, ValueKind = kind };
	}

	/// <summary>
	/// The view index of a multiview program, read the way Unity's shader library declares it: <c>gl_ViewID</c> in the
	/// <c>OVR_multiview</c> constant buffer (UNITY_DECLARE_MULTIVIEW). Unity's compiler turns that back into the view index
	/// on multiview platforms; elsewhere it is an ordinary constant.
	/// </summary>
	private SpirvValue GetMultiviewViewId()
	{
		ConstantBuffer buffer = new(VulkanBindings.MultiviewBufferName, 16, false,
		[
			new ConstantBufferParameter("gl_ViewID", ShaderParamType.UInt, 1, 1, false, 0, 0),
			new ConstantBufferParameter("numViews_2", ShaderParamType.UInt, 1, 1, false, 0, 4),
		], []);
		int register = bindings.AddConstantBuffer(buffer);
		Program.ConstantBufferSizes[register] = 1;
		UsilOperand operand = RegisterOperand(UsilOperandType.ConstantBuffer, register, [0]);
		return new SpirvValue { Operand = operand, Kind = UsilValueKind.UInt };
	}

	private string GetInterpolation(uint id)
	{
		if (module.HasDecoration(id, SpirvDecoration.Flat))
		{
			return "nointerpolation";
		}
		List<string> parts = [];
		if (module.HasDecoration(id, SpirvDecoration.NoPerspective))
		{
			parts.Add("noperspective");
		}
		if (module.HasDecoration(id, SpirvDecoration.Centroid))
		{
			parts.Add("centroid");
		}
		if (module.HasDecoration(id, SpirvDecoration.Sample))
		{
			parts.Add("sample");
		}
		return string.Join(' ', parts);
	}

	private Variable DeclareOutput(uint id, SpirvType type, bool vertexStage)
	{
		if (type.Kind == SpirvTypeKind.Struct && IsPerVertexBlock(type))
		{
			Dictionary<int, Variable> members = [];
			for (int i = 0; i < type.Members.Length; i++)
			{
				SpirvType memberType = module.GetType(type.Members[i]);
				if (module.GetMemberDecorationValue(type.Id, i, SpirvDecoration.BuiltIn) is { } memberBuiltIn)
				{
					members[i] = DeclareBuiltInOutput((SpirvBuiltIn)memberBuiltIn, memberType, true);
				}
			}
			return new Variable { Kind = VariableKind.PerVertex, Type = type, Members = members };
		}
		if (module.GetDecorationValue(id, SpirvDecoration.BuiltIn) is { } builtIn)
		{
			return DeclareBuiltInOutput((SpirvBuiltIn)builtIn, type, false);
		}

		int count = GetComponentCount(type);
		uint? location = module.GetDecorationValue(id, SpirvDecoration.Location);
		if (count == 0 || location is null)
		{
			Notes.Add($"Output %{id} ({type.Kind}) is not supported.");
			return new Variable { Kind = VariableKind.Unsupported, Type = type };
		}
		UsilValueKind kind = GetKind(type);
		string name;
		int index;
		int register;
		int systemValue = 0;
		if (vertexStage)
		{
			uint component = module.GetDecorationValue(id, SpirvDecoration.Component) ?? 0;
			(name, index) = stageInterface.Varyings.GetValueOrDefault((location.Value, component), ("TEXCOORD", (int)location.Value));
			register = outputRegisterCount++;
		}
		else
		{
			(name, index) = ("SV_Target", (int)location.Value);
			register = (int)location.Value;
			outputRegisterCount = Math.Max(outputRegisterCount, register + 1);
			systemValue = 64;
		}
		string semantic = index > 0 ? $"{name}{index.ToString(CultureInfo.InvariantCulture)}" : name;
		Program.Outputs.Add(new UsilInputOutput(TypeName(kind, count), semantic.ToLowerInvariant(), semantic, register, (1 << count) - 1, true, kind, name, index, systemValue));
		return new Variable { Kind = VariableKind.Output, Register = register, Type = type, ValueKind = kind };
	}

	private Variable DeclareBuiltInOutput(SpirvBuiltIn builtIn, SpirvType type, bool blockMember)
	{
		switch (builtIn)
		{
			case SpirvBuiltIn.Position:
				{
					int register = outputRegisterCount++;
					Program.Outputs.Add(new UsilInputOutput("float4", "position", "SV_POSITION", register, 0xF, true, UsilValueKind.Float, "SV_POSITION", 0, 1));
					return new Variable { Kind = VariableKind.Output, Register = register, Type = type, ValueKind = UsilValueKind.Float, BuiltIn = builtIn };
				}
			case SpirvBuiltIn.FragDepth:
				Program.Outputs.Add(new UsilInputOutput("float", "oDepth", "SV_Depth", -1, 1, true, UsilValueKind.Float, "SV_Depth", 0, 65));
				return new Variable { Kind = VariableKind.Output, Register = -1, Type = type, ValueKind = UsilValueKind.Float, SpecialOperand = UsilOperandType.OutputDepth, BuiltIn = builtIn };
			case SpirvBuiltIn.Layer:
			case SpirvBuiltIn.ViewportIndex:
				{
					int register = outputRegisterCount++;
					string semantic = builtIn == SpirvBuiltIn.Layer ? "SV_RenderTargetArrayIndex" : "SV_ViewportArrayIndex";
					Program.Outputs.Add(new UsilInputOutput("uint", semantic.ToLowerInvariant(), semantic, register, 1, true, UsilValueKind.UInt, semantic, 0, builtIn == SpirvBuiltIn.Layer ? 4 : 5));
					return new Variable { Kind = VariableKind.Output, Register = register, Type = type, ValueKind = UsilValueKind.UInt, BuiltIn = builtIn };
				}
			default:
				{
					// Point size has no use in Direct3D 11, and clip distances are not converted: both are written to scratch storage.
					if (blockMember && !UsesMember(builtIn))
					{
						return new Variable { Kind = VariableKind.Unsupported, Type = type, BuiltIn = builtIn };
					}
					if (builtIn is SpirvBuiltIn.ClipDistance or SpirvBuiltIn.CullDistance)
					{
						Notes.Add($"The {builtIn} output is not converted and is dropped.");
					}
					if (type.Kind == SpirvTypeKind.Array)
					{
						Variable array = DeclareIndexable(type);
						return new Variable { Kind = array.Kind, Register = array.Register, Type = array.Type, ValueKind = array.ValueKind, BuiltIn = builtIn };
					}
					return new Variable { Kind = VariableKind.Temporary, Register = -1, Type = type, ValueKind = GetKind(type), BuiltIn = builtIn };
				}
		}
	}

	/// <summary>
	/// Whether any store writes the gl_PerVertex member with <paramref name="builtIn"/>.
	/// </summary>
	private bool UsesMember(SpirvBuiltIn builtIn)
	{
		foreach (SpirvInstruction instruction in module.Instructions)
		{
			if (instruction.Op is SpirvOp.AccessChain or SpirvOp.InBoundsAccessChain && instruction.OperandCount > 3
				&& module.Definitions.TryGetValue(instruction[2], out SpirvInstruction? variable) && variable.Op == SpirvOp.Variable
				&& (SpirvStorageClass)variable[2] == SpirvStorageClass.Output && module.TryGetConstantValue(instruction[3], out uint member))
			{
				SpirvType block = module.GetType(module.GetType(variable[0]).ElementType);
				if (block.Kind == SpirvTypeKind.Struct && module.GetMemberDecorationValue(block.Id, (int)member, SpirvDecoration.BuiltIn) == (uint)builtIn)
				{
					return true;
				}
			}
		}
		return false;
	}

	/// <summary>
	/// Finds the function and private arrays that only ever hold one constant: HLSLcc's immediate constant buffer, which
	/// glslang stores into a local array before use.
	/// </summary>
	private void FindConstantArrays()
	{
		HashSet<uint> rejected = [];
		foreach (SpirvInstruction instruction in module.Instructions)
		{
			switch (instruction.Op)
			{
				case SpirvOp.Variable when instruction.OperandCount > 3 && (SpirvStorageClass)instruction[2] is SpirvStorageClass.Function or SpirvStorageClass.Private:
					AddConstantArray(instruction[1], instruction[3], rejected);
					break;
				case SpirvOp.Store:
					if (module.Definitions.TryGetValue(instruction[0], out SpirvInstruction? target) && target.Op == SpirvOp.Variable)
					{
						AddConstantArray(instruction[0], instruction[1], rejected);
					}
					else if (GetRoot(instruction[0]) is not 0 and uint root)
					{
						rejected.Add(root);
					}
					break;
				case SpirvOp.FunctionCall:
					foreach (uint argument in instruction.GetOperands(3))
					{
						if (GetRoot(argument) is not 0 and uint root)
						{
							rejected.Add(root);
						}
					}
					break;
			}
		}
		foreach (uint id in rejected)
		{
			constantArrays.Remove(id);
		}
	}

	private void AddConstantArray(uint variable, uint value, HashSet<uint> rejected)
	{
		if (!module.Definitions.TryGetValue(value, out SpirvInstruction? constant) || constant.Op != SpirvOp.ConstantComposite
			|| module.GetType(constant[0]).Kind != SpirvTypeKind.Array || (constantArrays.TryGetValue(variable, out uint existing) && existing != value))
		{
			rejected.Add(variable);
			return;
		}
		constantArrays[variable] = value;
	}

	/// <summary>
	/// Declares a constant array as the immediate constant buffer: one uint4 per element with the raw bits.
	/// </summary>
	private Variable? DeclareImmediateArray(SpirvType type, uint constant)
	{
		SpirvType element = module.GetType(type.ElementType);
		if (GetComponentCount(element) == 0 || GetValue(constant).Elements is not { } elements)
		{
			return null;
		}
		UsilLocal local = new("uint4", UsilOperand.GetTypeShortForm(UsilOperandType.ImmediateConstantBuffer), UsilLocalType.Vector4, true);
		foreach (SpirvValue value in elements)
		{
			if (value.Operand is not { IsImmediate: true } operand)
			{
				return null;
			}
			uint[] bits = GetImmediateBits(operand);
			UsilOperand vector = new();
			vector.OperandType = UsilOperandType.ImmediateInt;
			vector.ImmInt = Enumerable.Range(0, 4).Select(i => i < bits.Length ? unchecked((int)bits[i]) : 0).ToArray();
			vector.Mask = Lanes(4);
			vector.ValueKind = UsilValueKind.UInt;
			local.DefaultValues.Add(vector);
		}
		local.ArrayLength = local.DefaultValues.Count;
		Program.Locals.Add(local);
		hasImmediateArray = true;
		return new Variable { Kind = VariableKind.ImmediateArray, Type = type, ValueKind = GetKind(element) };
	}

	private Variable DeclareIndexable(SpirvType type)
	{
		SpirvType element = module.GetType(type.ElementType);
		if (GetComponentCount(element) == 0 || type.Count <= 0)
		{
			return new Variable { Kind = VariableKind.Unsupported, Type = type };
		}
		int register = indexableCount++;
		UsilLocal local = new("float4", UsilOperand.GetTypeShortForm(UsilOperandType.IndexableTempRegister) + register.ToString(CultureInfo.InvariantCulture), UsilLocalType.Vector4, true);
		local.ArrayLength = type.Count;
		Program.Locals.Add(local);
		return new Variable { Kind = VariableKind.Indexable, Register = register, Type = type, ValueKind = GetKind(element) };
	}

	/// <summary>
	/// Declares the module's global variables other than inputs and outputs, and writes the initial values of private ones.
	/// </summary>
	private void DeclareGlobals()
	{
		foreach (SpirvInstruction definition in module.GlobalVariables)
		{
			uint id = definition[1];
			if (variables.ContainsKey(id))
			{
				continue;
			}
			SpirvStorageClass storage = (SpirvStorageClass)definition[2];
			SpirvType type = module.GetType(module.GetType(definition[0]).ElementType);
			switch (storage)
			{
				case SpirvStorageClass.Private:
					DeclareLocalVariable(definition, type);
					break;
				case SpirvStorageClass.Uniform when type.Kind == SpirvTypeKind.Struct && module.HasDecoration(type.Id, SpirvDecoration.BufferBlock):
				case SpirvStorageClass.StorageBuffer:
					variables[id] = DeclareStorageBuffer(id, type);
					break;
				case SpirvStorageClass.Uniform:
				case SpirvStorageClass.PushConstant:
					variables[id] = DeclareUniformBlock(id, type, storage);
					break;
				case SpirvStorageClass.UniformConstant:
					variables[id] = DeclareResource(id, type);
					break;
				case SpirvStorageClass.Input:
				case SpirvStorageClass.Output:
					// Not in the entry point's interface, so this stage does not use it.
					break;
				default:
					variables[id] = new Variable { Kind = VariableKind.Unsupported, Type = type };
					break;
			}
		}
	}

	/// <summary>
	/// Declares a function or private variable and writes its initializer.
	/// </summary>
	private void DeclareLocalVariable(SpirvInstruction definition, SpirvType type)
	{
		uint id = definition[1];
		if (!variables.ContainsKey(id))
		{
			Variable variable;
			if (GetComponentCount(type) > 0)
			{
				variable = new Variable { Kind = VariableKind.Temporary, Register = -1, Type = type, ValueKind = GetKind(type) };
			}
			else if (type.Kind == SpirvTypeKind.Array && !hasImmediateArray && constantArrays.TryGetValue(id, out uint constant) && DeclareImmediateArray(type, constant) is { } immediate)
			{
				variable = immediate;
			}
			else if (type.Kind == SpirvTypeKind.Array)
			{
				variable = DeclareIndexable(type);
			}
			else
			{
				variable = new Variable { Kind = VariableKind.Unsupported, Type = type };
			}
			variables[id] = variable;
		}

		// A function inlined twice declares its variables again; they keep their registers and get their initializer again.
		if (definition.OperandCount > 3)
		{
			StoreValue(new AccessPath(id, []), definition[3]);
		}
	}

	/// <summary>
	/// Declares a read-only storage buffer in the two shapes HLSLcc writes them: a runtime array of structs holding one
	/// array of 32-bit words (a StructuredBuffer, the stride of the array is the element size) or a runtime array of words
	/// (a ByteAddressBuffer).
	/// </summary>
	private Variable DeclareStorageBuffer(uint id, SpirvType type)
	{
		bool readOnly = type.Kind == SpirvTypeKind.Struct && type.Members.Length == 1 && (module.HasMemberDecoration(type.Id, 0, SpirvDecoration.NonWritable) || module.HasDecoration(id, SpirvDecoration.NonWritable));
		SpirvType? array = type.Kind == SpirvTypeKind.Struct && type.Members.Length == 1 ? module.GetType(type.Members[0]) : null;
		if (!readOnly || array is not { Kind: SpirvTypeKind.RuntimeArray })
		{
			Notes.Add($"Storage buffer %{id} is writable or has a layout that is not supported.");
			return new Variable { Kind = VariableKind.Unsupported, Type = type };
		}
		SpirvType element = module.GetType(array.ElementType);
		int stride = (int)(module.GetDecorationValue(array.Id, SpirvDecoration.ArrayStride) ?? 4);
		UsilResourceType resourceType;
		if (element.IsScalar && element.Width == 32)
		{
			resourceType = UsilResourceType.ByteAddressBuffer;
		}
		else if (element.Kind == SpirvTypeKind.Struct && element.Members.Length == 1 && module.GetType(element.Members[0]) is { Kind: SpirvTypeKind.Array } words
			&& module.GetType(words.ElementType) is { IsScalar: true, Width: 32 })
		{
			resourceType = UsilResourceType.StructuredBuffer;
		}
		else
		{
			Notes.Add($"Storage buffer %{id} has a layout that is not supported.");
			return new Variable { Kind = VariableKind.Unsupported, Type = type };
		}
		uint set = module.GetDecorationValue(id, SpirvDecoration.DescriptorSet) ?? 0;
		uint binding = module.GetDecorationValue(id, SpirvDecoration.Binding) ?? 0;
		int register = bindings.GetTextureRegister(set, binding);
		Program.Resources[register] = new UsilResource(register, resourceType, "uint", UsilValueKind.UInt, 0, resourceType == UsilResourceType.StructuredBuffer ? stride : 0, false);
		return new Variable { Kind = VariableKind.StorageBuffer, Register = register, Type = type, Binding = (set, binding) };
	}

	private Variable DeclareUniformBlock(uint id, SpirvType type, SpirvStorageClass storage)
	{
		if (type.Kind != SpirvTypeKind.Struct)
		{
			Notes.Add($"Uniform %{id} is not a block, which is not supported.");
			return new Variable { Kind = VariableKind.Unsupported, Type = type };
		}
		uint set = module.GetDecorationValue(id, SpirvDecoration.DescriptorSet) ?? 0;
		uint binding = module.GetDecorationValue(id, SpirvDecoration.Binding) ?? 0;
		if (storage == SpirvStorageClass.PushConstant)
		{
			// Push constants have no descriptor; they are kept apart from every real binding.
			set = 0xFFFF;
			binding = 0;
		}
		if (!bindings.TryGetConstantBuffer(set, binding, 0, out int register, out _))
		{
			register = bindings.GetUnnamedBufferRegister(set, binding);
		}
		int size = GetStructSize(type);
		Program.ConstantBufferSizes[register] = Math.Max(Program.ConstantBufferSizes.GetValueOrDefault(register), (size + 15) / 16);
		return new Variable { Kind = VariableKind.UniformBlock, Register = register, Type = type, Binding = (set, binding) };
	}

	/// <summary>
	/// The size in bytes of a block: the end of its last member.
	/// </summary>
	private int GetStructSize(SpirvType type)
	{
		int end = 0;
		for (int i = 0; i < type.Members.Length; i++)
		{
			int offset = (int)(module.GetMemberDecorationValue(type.Id, i, SpirvDecoration.Offset) ?? 0);
			end = Math.Max(end, offset + GetTypeSize(module.GetType(type.Members[i]), type.Id, i));
		}
		return end;
	}

	private int GetTypeSize(SpirvType type, uint parent, int member)
	{
		switch (type.Kind)
		{
			case SpirvTypeKind.Bool:
			case SpirvTypeKind.Int:
			case SpirvTypeKind.Float:
				return type.Width / 8;
			case SpirvTypeKind.Vector:
				return type.Count * GetTypeSize(module.GetType(type.ElementType), 0, 0);
			case SpirvTypeKind.Matrix:
				{
					int stride = (int)(module.GetMemberDecorationValue(parent, member, SpirvDecoration.MatrixStride) ?? 16);
					return type.Count * stride;
				}
			case SpirvTypeKind.Array:
				{
					int stride = (int)(module.GetDecorationValue(type.Id, SpirvDecoration.ArrayStride) ?? 16);
					return type.Count * stride;
				}
			case SpirvTypeKind.Struct:
				return GetStructSize(type);
			default:
				return 0;
		}
	}

	private Variable DeclareResource(uint id, SpirvType type)
	{
		uint set = module.GetDecorationValue(id, SpirvDecoration.DescriptorSet) ?? 0;
		uint binding = module.GetDecorationValue(id, SpirvDecoration.Binding) ?? 0;
		switch (type.Kind)
		{
			case SpirvTypeKind.Image:
				{
					int register = type.Sampled == 2 && type.Dim != SpirvDim.SubpassData ? bindings.GetUavRegister(set, binding) : bindings.GetTextureRegister(set, binding);
					AddResource(register, type);
					return new Variable { Kind = VariableKind.Resource, Type = type, Binding = (set, binding), Resource = new SpirvValue { Texture = register, ImageType = type } };
				}
			case SpirvTypeKind.SampledImage:
				{
					SpirvType image = module.GetType(type.ElementType);
					int register = bindings.GetCombinedSamplerRegister(set, binding);
					AddResource(register, image);
					Program.Samplers.TryAdd(register, false);
					return new Variable { Kind = VariableKind.Resource, Type = type, Binding = (set, binding), Resource = new SpirvValue { Texture = register, Sampler = register, ImageType = image } };
				}
			case SpirvTypeKind.Sampler:
				{
					int register = bindings.GetSamplerRegister(set, binding);
					Program.Samplers.TryAdd(register, false);
					return new Variable { Kind = VariableKind.Resource, Type = type, Binding = (set, binding), Resource = new SpirvValue { Sampler = register } };
				}
			default:
				Notes.Add($"Uniform constant %{id} ({type.Kind}) is not supported.");
				return new Variable { Kind = VariableKind.Unsupported, Type = type };
		}
	}

	private void AddResource(int register, SpirvType image)
	{
		SpirvType sampled = module.GetType(image.ElementType);
		(string elementType, UsilValueKind kind) = sampled.Kind == SpirvTypeKind.Int
			? (sampled.Signed ? ("int4", UsilValueKind.Int) : ("uint4", UsilValueKind.UInt))
			: ("float4", UsilValueKind.Float);
		UsilResourceType resourceType = image.Dim switch
		{
			SpirvDim.Dim1D => image.Arrayed ? UsilResourceType.Texture1DArray : UsilResourceType.Texture1D,
			SpirvDim.Dim3D => UsilResourceType.Texture3D,
			SpirvDim.Cube => image.Arrayed ? UsilResourceType.TextureCubeArray : UsilResourceType.TextureCube,
			SpirvDim.Buffer => UsilResourceType.Buffer,
			_ when image.Multisampled => image.Arrayed ? UsilResourceType.Texture2DMSArray : UsilResourceType.Texture2DMS,
			_ => image.Arrayed ? UsilResourceType.Texture2DArray : UsilResourceType.Texture2D,
		};
		// A subpass input is the framebuffer fetch of a Vulkan render pass; on other APIs Unity reads it as a texture.
		bool subpass = image.Dim == SpirvDim.SubpassData;
		if (subpass)
		{
			subpassImages.Add(register);
		}
		bool writable = image.Sampled == 2 && !subpass;
		UsilResource resource = new(register, resourceType, elementType, kind, 0, 0, writable);
		(writable ? Program.Uavs : Program.Resources)[register] = resource;
		if (resourceType is UsilResourceType.TextureCubeArray or UsilResourceType.Texture2DMS or UsilResourceType.Texture2DMSArray || writable)
		{
			NeedsShaderModel5 = true;
		}
	}

	private static string TypeName(UsilValueKind kind, int count)
	{
		string baseName = kind switch
		{
			UsilValueKind.Int => "int",
			UsilValueKind.UInt => "uint",
			_ => "float",
		};
		return count <= 1 ? baseName : string.Create(CultureInfo.InvariantCulture, $"{baseName}{count}");
	}
}
