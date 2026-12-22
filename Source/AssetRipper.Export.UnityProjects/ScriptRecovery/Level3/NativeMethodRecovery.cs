using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using Cpp2IL.Core.ISIL;
using Cpp2IL.Core.InstructionSets;
using Cpp2IL.Core.Model.Contexts;
using Iced.Intel;
using IcedRegister = Iced.Intel.Register;
using IsilInstruction = Cpp2IL.Core.ISIL.Instruction;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;

/// <summary>
/// Recovers method bodies from native code when Cpp2IL's analysis proves an unambiguous shape.
/// </summary>
/// <remarks>
/// Cpp2IL's analysis is best effort: it can drop operations, ignore operand widths, or misattribute arguments.
/// So its result is only trusted when two independent checks agree:
/// <list type="number">
/// <item>Every analyzed instruction belongs to a small set of shapes whose meaning cannot be misread,
/// and every operand type-checks against the method's metadata:
/// an empty body; returning a constant, a parameter or a field of <c>this</c>; storing constants or parameters in fields of <c>this</c>;
/// adding a constant to an integer field of <c>this</c>; a constructor made of constant field initializers and the parameterless
/// base constructor; and <c>base.Method()</c> from an override.</item>
/// <item>The machine code, decoded independently, only moves values: no arithmetic, conversion, comparison or branch.
/// Every memory read through <c>this</c> is exactly one analyzed field load, with the field's size, and the memory writes
/// through <c>this</c> are exactly the analyzed field stores. This rejects what the analysis can hide, for example a
/// byte load that truncates an int field, or one wide store that initializes two adjacent fields.</item>
/// </list>
/// Anything else keeps the stub. Only the 64-bit x86 analysis is used, because it is the only one Cpp2IL implements fully.
/// </remarks>
public sealed class NativeMethodRecovery
{
	/// <summary>
	/// Methods larger than this cannot have an accepted shape, so they are not analyzed.
	/// </summary>
	public const int MaxAnalyzedBytes = 256;

	public readonly record struct Result(string? Pattern, string? Reason, bool Analyzed);

	private NativeMethodRecovery()
	{
	}

	/// <summary>
	/// Creates the recovery for a game, or returns null when its instruction set has no usable analysis.
	/// </summary>
	public static NativeMethodRecovery? Create(ApplicationAnalysisContext context, out string? note)
	{
		if (context.InstructionSet is not X86InstructionSet || context.Binary.is32Bit)
		{
			note = context.InstructionSet is X86InstructionSet
				? "Cpp2IL's analysis models the 64-bit calling convention only, so 32-bit x86 methods keep stubs."
				: $"Cpp2IL's analysis is not reliable for {context.InstructionSet.GetType().Name}, so native methods keep stubs.";
			return null;
		}
		note = null;
		return new NativeMethodRecovery();
	}

	public Result TryRecover(MethodDefinition method, MethodAnalysisContext context)
	{
		if (GetIneligibility(method, context) is { } reason)
		{
			return new Result(null, reason, false);
		}
		try
		{
			context.Analyze();
			// Building the body imports references into the module, which other threads may do at the same time.
			lock (method.DeclaringModule!)
			{
				return Match(method, context);
			}
		}
		catch (Exception ex)
		{
			return new Result(null, $"analysis failed: {ex.GetType().Name}", true);
		}
		finally
		{
			context.ReleaseAnalysisData();
		}
	}

	private static string? GetIneligibility(MethodDefinition method, MethodAnalysisContext context)
	{
		if (method.CilMethodBody is null || method.IsAbstract)
		{
			return "no body";
		}
		if (method.IsConstructor && method.IsStatic)
		{
			return "static constructor";
		}
		if (method.GenericParameters.Count > 0 || HasGenericDeclaringType(method.DeclaringType))
		{
			return "generic code";
		}
		if (!method.IsStatic && method.DeclaringType!.IsValueType)
		{
			return "struct method";
		}
		if (method.Signature is not { } signature
			|| signature.ReturnType is ByReferenceTypeSignature or PointerTypeSignature
			|| signature.ParameterTypes.Any(p => p is ByReferenceTypeSignature or PointerTypeSignature))
		{
			return "by-reference or pointer signature";
		}
		int size = context.RawBytes.Length;
		if (size == 0)
		{
			return "no native code";
		}
		if (size > MaxAnalyzedBytes)
		{
			return "too large for an accepted shape";
		}
		return null;
	}

	private static bool HasGenericDeclaringType(TypeDefinition? type)
	{
		for (; type is not null; type = type.DeclaringType)
		{
			if (type.GenericParameters.Count > 0)
			{
				return true;
			}
		}
		return false;
	}

	private static Result Reject(string reason) => new(null, reason, true);

	/// <summary>
	/// What the accepted shape does with memory, for the machine code check.
	/// </summary>
	private sealed class MemoryUse
	{
		public List<(long Offset, int Size)> Stores { get; } = [];
		public HashSet<(long Offset, int Size)> Loads { get; } = [];
		public HashSet<FieldDefinition> FieldsRead { get; } = [];
		public HashSet<FieldDefinition> FieldsWritten { get; } = [];
		public bool HasCall { get; set; }
		public string? ThisRegister { get; set; }

		/// <summary>
		/// The analysis does not keep the order of loads and stores of one field: it can show a field read
		/// after a store to it, where the machine code read it before. So no field may be both read and written.
		/// </summary>
		public bool HasReadWriteConflict => FieldsRead.Overlaps(FieldsWritten);
	}

	private static Result Match(MethodDefinition method, MethodAnalysisContext context)
	{
		if (context.AnalysisWarnings is { Count: > 0 })
		{
			return Reject("analysis warnings");
		}
		List<IsilInstruction> code = (context.ConvertedIsil ?? []).Where(i => i.OpCode != OpCode.Nop).ToList();
		if (code.Count == 0)
		{
			return Reject("no analyzed instructions");
		}
		if (code[^1].OpCode != OpCode.Return || code.Count(i => i.OpCode == OpCode.Return) != 1)
		{
			return Reject("control flow");
		}

		ModuleDefinition module = method.DeclaringModule!;
		TypeSignature returnType = method.Signature!.ReturnType;
		bool isVoid = returnType.ElementType == ElementType.Void;
		List<CilInstruction> il = [];
		List<string> shapes = [];
		MemoryUse memory = new();
		bool calledBaseConstructor = false;
		bool keepStub = false;

		for (int index = 0; index < code.Count; index++)
		{
			IsilInstruction instruction = code[index];
			memory.ThisRegister ??= FindThisRegister(instruction);
			switch (instruction.OpCode)
			{
				case OpCode.Move when instruction.Operands.Count == 2 && instruction.Operands[0] is FieldReference target:
					{
						if (!TryGetOwnField(method, target, out FieldDefinition? field, out string? reason))
						{
							return Reject(reason);
						}
						if (field.IsInitOnly && !method.IsConstructor)
						{
							return Reject("stores to a read-only field");
						}
						if (GetFieldSize(field) is not { } size)
						{
							return Reject("stores to a struct field");
						}
						memory.Stores.Add((target.Offset, size));
						if (!memory.FieldsWritten.Add(field))
						{
							return Reject("a field is written twice");
						}
						il.Add(new CilInstruction(CilOpCodes.Ldarg_0));
						if (!TryLoadValue(method, context, instruction.Operands[1], field.Signature!.FieldType, il, memory, out reason))
						{
							return Reject(reason);
						}
						bool initializer = method.IsConstructor && !calledBaseConstructor;
						if (initializer && method.DeclaringType!.Methods.Count(m => m.IsConstructor && !m.IsStatic) != 1)
						{
							// If another constructor stays a stub, the decompiler cannot move the values back to the fields.
							return Reject("field initializers in one of several constructors");
						}
						if (!TryEmitStore(method, field, initializer, il, out reason))
						{
							return Reject(reason);
						}
						shapes.Add(initializer ? "field initializer" : "field store");
						break;
					}
				case OpCode.Add or OpCode.Subtract when instruction.Operands.Count == 3
					&& instruction.Operands[0] is FieldReference destination
					&& instruction.Operands[1] is FieldReference source
					&& instruction.Operands[2] is Immediate amount:
					{
						if (!TryGetOwnField(method, destination, out FieldDefinition? field, out string? reason))
						{
							return Reject(reason);
						}
						if (!TryGetOwnField(method, source, out FieldDefinition? sourceField, out reason) || sourceField != field)
						{
							return Reject(reason ?? "arithmetic on two fields");
						}
						ElementType elementType = field.Signature!.FieldType.ElementType;
						if (elementType is not (ElementType.I4 or ElementType.I8) || field.IsInitOnly || IsBackingField(field))
						{
							return Reject("arithmetic on a field that is not a writable int or long");
						}
						memory.Stores.Add((destination.Offset, GetFieldSize(field)!.Value));
						// The in-place update reads the field itself; any other read or write of it is a conflict.
						if (!memory.FieldsWritten.Add(field))
						{
							return Reject("a field is written twice");
						}
						// The compiler writes "x -= 5" as a subtraction, so a negative addend is emitted as one.
						bool add = instruction.OpCode == OpCode.Add;
						long value = amount.Value;
						if (value < 0 && value != long.MinValue)
						{
							add = !add;
							value = -value;
						}
						if (elementType == ElementType.I4 && value is < int.MinValue or > int.MaxValue)
						{
							return Reject("constant out of range");
						}
						il.Add(new CilInstruction(CilOpCodes.Ldarg_0));
						il.Add(new CilInstruction(CilOpCodes.Ldarg_0));
						il.Add(new CilInstruction(CilOpCodes.Ldfld, Import(module, field)));
						AddInteger(il, value, elementType == ElementType.I8);
						il.Add(new CilInstruction(add ? CilOpCodes.Add : CilOpCodes.Sub));
						il.Add(new CilInstruction(CilOpCodes.Stfld, Import(module, field)));
						shapes.Add("field arithmetic");
						break;
					}
				case OpCode.CallVoid when instruction.Operands.Count == 2
					&& instruction.Operands[0] is MethodAnalysisContext targetContext
					&& instruction.Operands[1] is LocalVariable { IsThis: true }:
					{
						memory.HasCall = true;
						MethodDefinition? target = targetContext.GetExtraData<MethodDefinition>("AsmResolverMethod");
						if (method.IsConstructor && !calledBaseConstructor && target is not null && IsParameterlessBaseConstructor(method, target))
						{
							calledBaseConstructor = true;
							shapes.Add("base constructor");
							il.Add(new CilInstruction(CilOpCodes.Ldarg_0));
							il.Add(new CilInstruction(CilOpCodes.Call, module.DefaultImporter.ImportMethod(target)));
						}
						else if (method.IsConstructor && !calledBaseConstructor && target is null && code.Count == 2
							&& targetContext.Name == ".ctor" && targetContext.Parameters.Count == 0 && StubCallsParameterlessBaseConstructor(method))
						{
							// A generic base type, for example UnityEvent<int>: the stub already calls its parameterless constructor.
							calledBaseConstructor = true;
							keepStub = true;
							shapes.Add("base constructor");
						}
						else if (!method.IsConstructor && target is not null && IsOverriddenBaseMethod(method, target))
						{
							shapes.Add("base call");
							il.Add(new CilInstruction(CilOpCodes.Ldarg_0));
							il.Add(new CilInstruction(CilOpCodes.Call, module.DefaultImporter.ImportMethod(target)));
						}
						else
						{
							return Reject(target is null ? "unresolved call" : "call");
						}
						break;
					}
				case OpCode.Move when instruction.Operands.Count == 2
					&& instruction.Operands[0] is LocalVariable { IsReturn: true } returnLocal
					&& index == code.Count - 2
					&& code[^1].Operands.Count == 1
					&& ReferenceEquals(code[^1].Operands[0], returnLocal):
					{
						// "returnVal = value; return returnVal;"
						if (isVoid)
						{
							return Reject("value returned from a void method");
						}
						if (!TryLoadValue(method, context, instruction.Operands[1], returnType, il, memory, out string? reason))
						{
							return Reject(reason);
						}
						il.Add(new CilInstruction(CilOpCodes.Ret));
						shapes.Add("return");
						index++;
						break;
					}
				case OpCode.Return when index == code.Count - 1:
					{
						if (instruction.Operands.Count == 0)
						{
							if (!isVoid)
							{
								return Reject("missing return value");
							}
						}
						else if (instruction.Operands.Count == 1 && !isVoid)
						{
							if (!TryLoadValue(method, context, instruction.Operands[0], returnType, il, memory, out string? reason))
							{
								return Reject(reason);
							}
							shapes.Add("return");
						}
						else
						{
							return Reject("unexpected return operands");
						}
						il.Add(new CilInstruction(CilOpCodes.Ret));
						break;
					}
				default:
					return Reject(instruction.OpCode switch
					{
						OpCode.Call or OpCode.CallVoid => "call",
						OpCode.Invalid or OpCode.NotImplemented => "unresolved native instruction",
						OpCode.Jump or OpCode.ConditionalJump or OpCode.IndirectJump => "control flow",
						_ => $"{instruction.OpCode} instruction",
					});
			}
		}

		if (method.IsConstructor && !calledBaseConstructor)
		{
			return Reject("constructor without a recognized base constructor call");
		}
		if (memory.HasReadWriteConflict)
		{
			return Reject("a field is both read and written");
		}
		if (memory.HasCall && memory.FieldsRead.Count > 0)
		{
			// The analysis moves field loads across calls, and the machine code check does not verify their order.
			return Reject("a field is read in a method with a call");
		}
		if (VerifyMachineCode(context, method, memory) is { } mismatch)
		{
			return Reject(mismatch);
		}
		if (!keepStub && !TryEmit(method, il))
		{
			return Reject("the recovered IL does not validate");
		}
		string pattern = shapes.Count == 0
			? "empty body"
			: string.Join(" + ", shapes.Distinct());
		return new Result(pattern, null, true);
	}

	private static string? FindThisRegister(IsilInstruction instruction)
	{
		foreach (object? operand in instruction.Operands)
		{
			LocalVariable? local = operand switch
			{
				LocalVariable variable => variable,
				FieldReference field => field.Local,
				_ => null,
			};
			if (local is { IsThis: true, Register: { } register })
			{
				return register.Name;
			}
		}
		return null;
	}

	/// <summary>
	/// Checks the machine code itself, independently of the analysis.
	/// </summary>
	/// <returns>Why the code does not match the accepted shape, or null if it does.</returns>
	private static string? VerifyMachineCode(MethodAnalysisContext context, MethodDefinition method, MemoryUse memory)
	{
		byte[] bytes = context.RawBytes.ToArray();
		ulong start = context.UnderlyingPointer;
		ulong end = start + (ulong)bytes.Length;
		Decoder decoder = Decoder.Create(64, new ByteArrayCodeReader(bytes));
		decoder.IP = start;
		InstructionInfoFactory infoFactory = new();

		bool windows = IsWindows(context);
		HashSet<IcedRegister> thisRegisters = [];
		if (!method.IsStatic)
		{
			IcedRegister entry = memory.ThisRegister is { } name && Enum.TryParse(name, true, out IcedRegister parsed)
				? parsed.GetFullRegister()
				: windows ? IcedRegister.RCX : IcedRegister.RDI;
			thisRegisters.Add(entry);
		}
		IcedRegister[] volatileRegisters = windows
			? [IcedRegister.RAX, IcedRegister.RCX, IcedRegister.RDX, IcedRegister.R8, IcedRegister.R9, IcedRegister.R10, IcedRegister.R11]
			: [IcedRegister.RAX, IcedRegister.RCX, IcedRegister.RDX, IcedRegister.RSI, IcedRegister.RDI, IcedRegister.R8, IcedRegister.R9, IcedRegister.R10, IcedRegister.R11];

		List<(long Offset, int Size)> stores = [];
		while (decoder.IP < end)
		{
			decoder.Decode(out Iced.Intel.Instruction instruction);
			if (instruction.IsInvalid)
			{
				return "undecodable machine code";
			}
			if (GetDisallowedReason(instruction, memory.HasCall, start, end) is { } disallowed)
			{
				return disallowed;
			}

			InstructionInfo info = infoFactory.GetInfo(instruction);
			foreach (UsedMemory used in info.GetUsedMemory())
			{
				if (used.Base is IcedRegister.RSP or IcedRegister.RBP or IcedRegister.ESP or IcedRegister.EBP)
				{
					continue; // Saved registers and spills
				}
				bool write = used.Access is OpAccess.Write or OpAccess.CondWrite or OpAccess.ReadWrite or OpAccess.ReadCondWrite;
				if (used.Base == IcedRegister.RIP)
				{
					if (write)
					{
						return "machine code writes global memory";
					}
					continue; // Constants and literals
				}
				if (used.Index != IcedRegister.None || !thisRegisters.Contains(used.Base.GetFullRegister()))
				{
					return "machine code accesses memory through another object";
				}
				(long, int) access = ((long)used.Displacement, used.MemorySize.GetSize());
				if (write)
				{
					stores.Add(access);
				}
				else if (!memory.Loads.Contains(access))
				{
					return "machine code reads memory that no analyzed field load explains";
				}
			}

			// Follow copies of this, and forget registers that are overwritten.
			if (instruction.Mnemonic == Mnemonic.Mov && instruction.Op0Kind == OpKind.Register && instruction.Op1Kind == OpKind.Register
				&& instruction.Op0Register.GetSize() == 8 && thisRegisters.Contains(instruction.Op1Register))
			{
				thisRegisters.Add(instruction.Op0Register);
				continue;
			}
			if (instruction.Mnemonic == Mnemonic.Call)
			{
				foreach (IcedRegister register in volatileRegisters)
				{
					thisRegisters.Remove(register);
				}
				continue;
			}
			foreach (UsedRegister used in info.GetUsedRegisters())
			{
				if (used.Access is OpAccess.Write or OpAccess.CondWrite or OpAccess.ReadWrite or OpAccess.ReadCondWrite)
				{
					thisRegisters.Remove(used.Register.GetFullRegister());
				}
			}
		}

		List<(long Offset, int Size)> expected = memory.Stores.Order().ToList();
		stores.Sort();
		return expected.SequenceEqual(stores) ? null : "machine code stores do not match the analyzed field stores";
	}

	/// <summary>
	/// Accepted shapes only move values, so anything that computes, converts, compares or branches means the analysis missed something.
	/// </summary>
	private static string? GetDisallowedReason(Iced.Intel.Instruction instruction, bool hasCall, ulong start, ulong end)
	{
		switch (instruction.Mnemonic)
		{
			case Mnemonic.Mov or Mnemonic.Movss or Mnemonic.Movsd or Mnemonic.Movaps or Mnemonic.Movups
				or Mnemonic.Movapd or Mnemonic.Movupd or Mnemonic.Movd or Mnemonic.Movq:
				return null;
			case Mnemonic.Movzx or Mnemonic.Movsx:
				// Loading a small field into a register is fine; extending a register is a conversion.
				return instruction.Op1Kind == OpKind.Memory ? null : "machine code converts a value";
			case Mnemonic.Xor or Mnemonic.Xorps or Mnemonic.Xorpd or Mnemonic.Pxor:
				// Only the zeroing idiom
				return instruction.Op0Kind == OpKind.Register && instruction.Op1Kind == OpKind.Register && instruction.Op0Register == instruction.Op1Register
					? null
					: "machine code computes a value";
			case Mnemonic.Ret or Mnemonic.Nop or Mnemonic.Int3 or Mnemonic.Endbr64 or Mnemonic.Push or Mnemonic.Pop:
				return null;
			case Mnemonic.Sub or Mnemonic.Add when instruction.Op0Kind == OpKind.Register && instruction.Op0Register == IcedRegister.RSP
				&& instruction.Op1Kind is OpKind.Immediate8 or OpKind.Immediate8to64 or OpKind.Immediate32 or OpKind.Immediate32to64:
				return null; // Stack frame
			case Mnemonic.Add or Mnemonic.Sub or Mnemonic.Inc or Mnemonic.Dec when instruction.Op0Kind == OpKind.Memory:
				return null; // Field arithmetic; the store check compares it with the analysis.
			case Mnemonic.Call when hasCall && instruction.Op0Kind == OpKind.NearBranch64:
				return null;
			case Mnemonic.Jmp when hasCall && instruction.Op0Kind == OpKind.NearBranch64
				&& (instruction.NearBranchTarget < start || instruction.NearBranchTarget >= end):
				return null; // Tail call
			default:
				return $"machine code has a {instruction.Mnemonic} instruction";
		}
	}

	/// <summary>
	/// The size of a field in memory, or null for struct fields, whose copies can take several stores.
	/// </summary>
	private static int? GetFieldSize(FieldDefinition field)
	{
		TypeSignature type = field.Signature!.FieldType;
		ElementType elementType = type.ElementType;
		if (type is TypeDefOrRefSignature { Type: { } typeReference } && type.IsValueType)
		{
			if (Resolve(typeReference) is { IsEnum: true } definition && definition.GetEnumUnderlyingType() is { } underlying)
			{
				elementType = underlying.ElementType;
			}
			else
			{
				return null;
			}
		}
		return elementType switch
		{
			ElementType.Boolean or ElementType.I1 or ElementType.U1 => 1,
			ElementType.I2 or ElementType.U2 or ElementType.Char => 2,
			ElementType.I4 or ElementType.U4 or ElementType.R4 => 4,
			ElementType.I8 or ElementType.U8 or ElementType.R8 or ElementType.I or ElementType.U => 8,
			_ when !type.IsValueType => 8,
			_ => null,
		};
	}

	/// <summary>
	/// The field must be an instance field of the method's own type, accessed through <c>this</c>.
	/// </summary>
	private static bool TryGetOwnField(MethodDefinition method, FieldReference reference, [NotNullWhen(true)] out FieldDefinition? field, [NotNullWhen(false)] out string? reason)
	{
		field = null;
		if (reference.Local is not { IsThis: true })
		{
			reason = "field of another object";
			return false;
		}
		if (reference.Field?.GetExtraData<FieldDefinition>("AsmResolverField") is not { } definition)
		{
			reason = "unresolved field";
			return false;
		}
		if (definition.IsStatic || definition.DeclaringType != method.DeclaringType)
		{
			reason = "field of another type";
			return false;
		}
		field = definition;
		reason = null;
		return true;
	}

	private static bool IsBackingField(FieldDefinition field)
	{
		return field.Name?.Value is { } name && name.StartsWith('<') && name.EndsWith(">k__BackingField", StringComparison.Ordinal);
	}

	/// <summary>
	/// The auto-property whose backing field this is, unless the method is one of its accessors.
	/// </summary>
	/// <remarks>
	/// IL2CPP inlines auto-property accessors, so native code accesses the backing field where the source used the property.
	/// </remarks>
	private static PropertyDefinition? GetPropertyOfBackingField(MethodDefinition method, FieldDefinition field)
	{
		if (!IsBackingField(field))
		{
			return null;
		}
		string name = field.Name!.Value[1..field.Name.Value.IndexOf('>')];
		PropertyDefinition? property = field.DeclaringType!.Properties.FirstOrDefault(p => p.Name == name);
		return property is null || property.GetMethod == method || property.SetMethod == method ? null : property;
	}

	/// <summary>
	/// Emits the store as the compiler did: property initializers store into the backing field before the base constructor,
	/// and other code uses the property's setter, because the backing field's name is not valid C#.
	/// </summary>
	private static bool TryEmitStore(MethodDefinition method, FieldDefinition field, bool initializer, List<CilInstruction> il, [NotNullWhen(false)] out string? reason)
	{
		ModuleDefinition module = method.DeclaringModule!;
		if (!initializer && GetPropertyOfBackingField(method, field) is { } property)
		{
			if (property.SetMethod is { } setter)
			{
				il.Add(new CilInstruction(setter.IsVirtual ? CilOpCodes.Callvirt : CilOpCodes.Call, setter));
				reason = null;
				return true;
			}
			if (!method.IsConstructor)
			{
				reason = "stores to the backing field of a property without a setter";
				return false;
			}
		}
		else if (!initializer && IsBackingField(field) && field.DeclaringType!.Properties.All(p => p.GetMethod != method && p.SetMethod != method))
		{
			reason = "stores to a backing field without a property";
			return false;
		}
		il.Add(new CilInstruction(CilOpCodes.Stfld, Import(module, field)));
		reason = null;
		return true;
	}

	/// <summary>
	/// Emits the IL that loads a constant, a parameter or a field of <c>this</c>, if it has exactly the expected type.
	/// </summary>
	private static bool TryLoadValue(MethodDefinition method, MethodAnalysisContext context, object operand, TypeSignature type, List<CilInstruction> il, MemoryUse memory, [NotNullWhen(false)] out string? reason)
	{
		reason = null;
		switch (operand)
		{
			case Immediate immediate:
				if (TryLoadConstant(immediate.Value, type, il))
				{
					return true;
				}
				reason = "constant does not fit the type";
				return false;
			case FloatLiteral single when type.ElementType == ElementType.R4:
				if (NumberConstants.FindSingle(BitConverter.SingleToUInt32Bits(single.Value)) is not { } number)
				{
					reason = "constant that C# does not have";
					return false;
				}
				il.Add(new CilInstruction(CilOpCodes.Ldc_R4, number));
				return true;
			case StringLiteral text when type.ElementType == ElementType.String:
				il.Add(new CilInstruction(CilOpCodes.Ldstr, text.Value));
				return true;
			case LocalVariable { IsThis: false, IsReturn: false, IsMethodInfo: false } local:
				{
					// The analysis's parameter list does not follow the method's parameter order, but parameter locals carry the parameter's name.
					if (context.ParameterLocals?.Contains(local) != true || string.IsNullOrEmpty(local.Name))
					{
						reason = "value is not a parameter";
						return false;
					}
					List<AsmResolver.DotNet.Collections.Parameter> matches = method.Parameters.Where(p => p.Name == local.Name).ToList();
					if (matches.Count != 1)
					{
						reason = "parameter name is ambiguous";
						return false;
					}
					if (!SignatureComparer.Default.Equals(matches[0].ParameterType, type))
					{
						reason = "parameter type differs";
						return false;
					}
					// The analysis assigns parameters to registers with a simplified calling convention, which is wrong for
					// struct parameters on non-Windows platforms and for parameters passed on the stack. So the register the
					// value really came from must be where the platform's calling convention puts this parameter.
					if (GetParameterRegister(method, matches[0].Index, IsWindows(context), out reason) is not { } expected)
					{
						reason ??= "parameter register unknown";
						return false;
					}
					if (!string.Equals(local.Register.Name, expected, StringComparison.OrdinalIgnoreCase))
					{
						reason = "parameter register differs from the calling convention";
						return false;
					}
					il.Add(new CilInstruction(CilOpCodes.Ldarg, matches[0]));
					return true;
				}
			case FieldReference fieldReference:
				{
					if (!TryGetOwnField(method, fieldReference, out FieldDefinition? field, out reason))
					{
						return false;
					}
					if (!SignatureComparer.Default.Equals(field.Signature!.FieldType, type))
					{
						reason = "field type differs";
						return false;
					}
					if (GetFieldSize(field) is not { } size)
					{
						reason = "loads a struct field";
						return false;
					}
					memory.Loads.Add((fieldReference.Offset, size));
					memory.FieldsRead.Add(field);
					il.Add(new CilInstruction(CilOpCodes.Ldarg_0));
					if (GetPropertyOfBackingField(method, field) is { GetMethod: { } getter })
					{
						il.Add(new CilInstruction(getter.IsVirtual ? CilOpCodes.Callvirt : CilOpCodes.Call, getter));
					}
					else
					{
						il.Add(new CilInstruction(CilOpCodes.Ldfld, Import(method.DeclaringModule!, field)));
					}
					return true;
				}
			default:
				reason = $"value is a {operand?.GetType().Name ?? "null"}";
				return false;
		}
	}

	private static bool IsWindows(MethodAnalysisContext context) => context.AppContext.Binary.GetType().Name == "PE";

	/// <summary>
	/// The register that holds a parameter when the method starts, under the x86-64 calling convention of the platform.
	/// IL2CPP passes <c>this</c> first and a hidden <c>MethodInfo</c> last.
	/// </summary>
	/// <returns>The register name, or null with a reason if the parameter is not in a register that can be determined simply.</returns>
	public static string? GetParameterRegister(MethodDefinition method, int index, bool windows, out string? reason)
	{
		MethodSignature signature = method.Signature!;
		reason = null;
		if (IsStructValue(signature.ReturnType))
		{
			// A struct return can take a hidden buffer argument before everything else.
			reason = "struct return";
			return null;
		}
		if (index < 0 || index >= signature.ParameterTypes.Count)
		{
			reason = "value is not a parameter";
			return null;
		}
		TypeSignature parameter = signature.ParameterTypes[index];
		if (IsStructValue(parameter))
		{
			reason = "struct parameter";
			return null;
		}
		int first = method.IsStatic ? 0 : 1;
		if (windows)
		{
			// Every argument takes one position: rcx, rdx, r8, r9, or xmm0-xmm3 at the same position. Structs are passed by value or by pointer, in one position.
			int position = first + index;
			if (position >= 4)
			{
				reason = "parameter passed on the stack";
				return null;
			}
			return IsFloatingPoint(parameter) ? $"xmm{position}" : WindowsIntegerRegisters[position];
		}
		// System V: integer and floating point arguments use separate register sequences. Structs are split across
		// either kind, or passed in memory, depending on their fields, so a struct before the parameter is not supported.
		int integer = first;
		int floating = 0;
		for (int i = 0; i < index; i++)
		{
			TypeSignature previous = signature.ParameterTypes[i];
			if (IsStructValue(previous))
			{
				reason = "struct parameter before the value";
				return null;
			}
			if (IsFloatingPoint(previous))
			{
				floating++;
			}
			else
			{
				integer++;
			}
		}
		if (IsFloatingPoint(parameter))
		{
			if (floating >= 8)
			{
				reason = "parameter passed on the stack";
				return null;
			}
			return $"xmm{floating}";
		}
		if (integer >= SystemVIntegerRegisters.Length)
		{
			reason = "parameter passed on the stack";
			return null;
		}
		return SystemVIntegerRegisters[integer];
	}

	private static readonly string[] WindowsIntegerRegisters = ["rcx", "rdx", "r8", "r9"];
	private static readonly string[] SystemVIntegerRegisters = ["rdi", "rsi", "rdx", "rcx", "r8", "r9"];

	private static bool IsFloatingPoint(TypeSignature type) => type.ElementType is ElementType.R4 or ElementType.R8;

	/// <summary>
	/// A value type other than a primitive or an enum.
	/// </summary>
	private static bool IsStructValue(TypeSignature type)
	{
		if (type.ElementType is ElementType.Void or ElementType.Boolean or ElementType.Char or ElementType.I1 or ElementType.U1
			or ElementType.I2 or ElementType.U2 or ElementType.I4 or ElementType.U4 or ElementType.I8 or ElementType.U8
			or ElementType.R4 or ElementType.R8 or ElementType.I or ElementType.U)
		{
			return false;
		}
		if (!type.IsValueType)
		{
			return false;
		}
		return !(type is TypeDefOrRefSignature { Type: { } reference } && (reference as TypeDefinition ?? Resolve(reference)) is { IsEnum: true });
	}

	/// <summary>
	/// Loads an integer immediate as a constant of the given type. Values outside the type's range are rejected,
	/// because they mean the native code did something else, for example one store that sets two adjacent fields.
	/// </summary>
	private static bool TryLoadConstant(long value, TypeSignature type, List<CilInstruction> il)
	{
		ElementType elementType = type.ElementType;
		if (type is TypeDefOrRefSignature { Type: { } enumType } && Resolve(enumType) is { IsEnum: true } definition
			&& definition.GetEnumUnderlyingType() is { } underlying)
		{
			elementType = underlying.ElementType;
		}
		(long Min, long Max)? range = elementType switch
		{
			ElementType.Boolean => (0, 1),
			ElementType.I1 => (sbyte.MinValue, sbyte.MaxValue),
			ElementType.U1 => (byte.MinValue, byte.MaxValue),
			ElementType.I2 => (short.MinValue, short.MaxValue),
			ElementType.U2 or ElementType.Char => (ushort.MinValue, ushort.MaxValue),
			ElementType.I4 => (int.MinValue, int.MaxValue),
			ElementType.U4 => (0, uint.MaxValue),
			_ => null,
		};
		if (range is { } r)
		{
			if (value < r.Min || value > r.Max)
			{
				return false;
			}
			il.Add(CilInstruction.CreateLdcI4(unchecked((int)value)));
			return true;
		}
		switch (elementType)
		{
			case ElementType.I8:
				AddInteger(il, value, true);
				return true;
			case ElementType.R4 when value == 0:
				il.Add(new CilInstruction(CilOpCodes.Ldc_R4, 0f));
				return true;
			case ElementType.R8 when value == 0:
				il.Add(new CilInstruction(CilOpCodes.Ldc_R8, 0d));
				return true;
		}
		if (value == 0 && !type.IsValueType)
		{
			il.Add(new CilInstruction(CilOpCodes.Ldnull));
			return true;
		}
		return false;
	}

	/// <summary>
	/// Loads an integer as the compiler does: a long that fits in an int is loaded as an int and widened.
	/// </summary>
	private static void AddInteger(List<CilInstruction> il, long value, bool isLong)
	{
		if (!isLong)
		{
			il.Add(CilInstruction.CreateLdcI4(unchecked((int)value)));
		}
		else if (value is >= int.MinValue and <= int.MaxValue)
		{
			il.Add(CilInstruction.CreateLdcI4((int)value));
			il.Add(new CilInstruction(CilOpCodes.Conv_I8));
		}
		else
		{
			il.Add(new CilInstruction(CilOpCodes.Ldc_I8, value));
		}
	}

	private static bool IsParameterlessBaseConstructor(MethodDefinition method, MethodDefinition target)
	{
		return target.IsConstructor && !target.IsStatic && target.Parameters.Count == 0
			&& method.DeclaringType!.BaseType is { } baseType
			&& target.DeclaringType is { } targetType
			&& SignatureComparer.Default.Equals(baseType, targetType);
	}

	/// <summary>
	/// True if the stub body is <c>base..ctor(); return;</c> with the base type's parameterless constructor.
	/// </summary>
	private static bool StubCallsParameterlessBaseConstructor(MethodDefinition method)
	{
		IList<CilInstruction> instructions = method.CilMethodBody!.Instructions;
		return instructions.Count == 3
			&& instructions[0].OpCode.Code == CilCode.Ldarg_0
			&& instructions[1].OpCode.Code == CilCode.Call
			&& instructions[1].Operand is IMethodDescriptor { Name.Value: ".ctor", Signature.ParameterTypes.Count: 0 } called
			&& called.DeclaringType is { } calledType
			&& method.DeclaringType!.BaseType is { } baseType
			&& SignatureComparer.Default.Equals(calledType, baseType)
			&& instructions[2].OpCode.Code == CilCode.Ret;
	}

	/// <summary>
	/// <c>base.Method()</c> from an override of the same parameterless method, if <c>base</c> really means that method.
	/// </summary>
	internal static bool IsOverriddenBaseMethod(MethodDefinition method, MethodDefinition target)
	{
		return method.IsVirtual && !method.IsNewSlot && !method.IsStatic && !target.IsStatic && !target.IsAbstract
			&& target.Name == method.Name && target.Parameters.Count == 0 && method.Parameters.Count == 0
			&& target.Signature!.ReturnType.ElementType == ElementType.Void
			&& IsNamedByBase(target, method.DeclaringType);
	}

	/// <summary>
	/// Whether <c>base</c> in a type reaches a method. A type between the two can override or hide it.
	/// </summary>
	private static bool IsNamedByBase(MethodDefinition target, TypeDefinition? type)
	{
		if (target.DeclaringType is null || type is null)
		{
			return false;
		}
		for (ITypeDefOrRef? current = type.BaseType; current is not null;)
		{
			if (SignatureComparer.Default.Equals(current, target.DeclaringType))
			{
				return true;
			}
			if (Resolve(current) is not { } between || VirtualMethods.Hides(between, target))
			{
				return false;
			}
			current = between.BaseType;
		}
		return false;
	}

	private static TypeDefinition? Resolve(ITypeDefOrRef type)
	{
		return type.ContextModule?.RuntimeContext is { } context ? type.Resolve(context) : null;
	}

	private static IFieldDescriptor Import(ModuleDefinition module, FieldDefinition field)
	{
		return field.DeclaringModule == module ? field : module.DefaultImporter.ImportField(field);
	}

	/// <summary>
	/// Replaces the body with the recovered IL, but only if the IL validates. Otherwise the stub stays.
	/// </summary>
	private static bool TryEmit(MethodDefinition method, List<CilInstruction> il)
	{
		CilMethodBody? stub = method.CilMethodBody;
		CilMethodBody body = new();
		body.Instructions.AddRange(il);
		body.Instructions.OptimizeMacros();
		method.CilMethodBody = body;
		try
		{
			body.MaxStack = (ushort)body.ComputeMaxStack();
			return true;
		}
		catch (Exception)
		{
			method.CilMethodBody = stub;
			return false;
		}
	}
}
