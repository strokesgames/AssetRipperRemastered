using LibCpp2IL.BinaryStructures;
using LibCpp2IL.Metadata;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// The functions of the runtime that answer questions about types. The class library needs them to choose its comparers, for example.
/// </summary>
/// <param name="machine">The machine.</param>
/// <param name="structures">The structures of the runtime.</param>
internal sealed class ReflectionCalls(EmulatedMachine machine, RuntimeStructures structures)
{
	private WitnessTypes Types => structures.Types;

	/// <summary>
	/// Finds the work of a method, or null if it is not done here.
	/// </summary>
	public Func<EmulatedMachine, ulong>? Find(WitnessMethod method)
	{
		if (method.Owner.Name is "System.Enum")
		{
			return method.Name switch
			{
				"InternalGetUnderlyingType" or "get_underlying_type" => _ => structures.GetTypeObject(GetType(0).Underlying),
				"InternalBoxEnum" => _ => BoxNumber(),
				_ => null,
			};
		}
		if (method.Owner.Name is not ("System.Type" or "System.MonoType" or "System.RuntimeType" or "System.RuntimeTypeHandle" or "System.Activator"))
		{
			return null;
		}
		return method.Name switch
		{
			"MakeGenericType" => _ => structures.GetTypeObject(Types.Get(GetDefinition(0), ReadTypes(1))),
			"CreateInstanceInternal" => _ => Create(GetType(0)),
			"HasInstantiation" or "get_IsGenericType" => _ => Answer(GetType(0) is { Definition: { } definition } type && (type.Arguments.Length > 0 || definition.GenericContainer is not null)),
			"IsGenericTypeDefinition" or "get_IsGenericTypeDefinition" => _ => Answer(GetType(0) is { Definition.GenericContainer: not null, Arguments.Length: 0 }),
			"IsGenericVariable" or "get_IsGenericParameter" => _ => Answer(GetType(0).IsParameter),
			"GetGenericTypeDefinition_impl" => _ => structures.GetTypeObject(Types.Get(GetDefinition(0), [])),
			"GetGenericArgumentsInternal" or "GetGenericArguments" => _ => CreateList(GetType(0).Arguments, method.Result.Element!),
			"IsArray" or "IsArrayImpl" => _ => Answer(GetType(0).IsArray),
			"IsByRef" or "IsByRefImpl" => _ => Answer(GetType(0).IsPlace),
			"IsPointer" or "IsPointerImpl" => _ => Answer(GetType(0).IsPointer),
			"IsPrimitive" or "IsPrimitiveImpl" => _ => Answer(GetType(0).IsPrimitive),
			"IsByRefLike" => _ => Answer(GetType(0).Definition is { IsByRefLike: true }),
			"GetAttributes" or "get_attributes" => _ => GetType(0).Definition?.Flags ?? 0x2101,
			"GetBaseType" or "get_BaseType" => _ => GetType(0).Parent is { } parent && !GetType(0).IsInterface ? structures.GetTypeObject(parent) : 0,
			"GetElementType" => _ => GetType(0).Element is { } element ? structures.GetTypeObject(element) : 0,
			"GetArrayRank" => _ => (ulong)GetType(0).Number,
			"GetCorElementType" => _ => (ulong)(GetType(0) is { Arguments.Length: > 0 } ? Il2CppTypeEnum.IL2CPP_TYPE_GENERICINST : GetType(0).Kind),
			"GetMetadataToken" => _ => GetType(0).Definition?.Token ?? 0,
			"get_Name" => _ => structures.NewText(GetName(GetType(0))),
			"get_Namespace" => _ => GetType(0) is { Definition: { } definition } ? string.IsNullOrEmpty(definition.Namespace) ? 0 : structures.NewText(definition.Namespace) : throw Unknown(),
			"getFullName" => _ => GetType(0) is { Definition: not null, Arguments.Length: 0 } plain ? structures.NewText(plain.Name) : throw Unknown(),
			"get_DeclaringType" => _ => GetType(0).Definition?.DeclaringType is { } outer ? structures.GetTypeObject(Types.Get(outer, [])) : 0,
			"make_array_type" => _ => structures.GetTypeObject(Types.GetArray(GetType(0), Math.Max((int)machine.GetArgument(1), 1))),
			"GetTypeCodeImplInternal" or "GetTypeCodeInternal" => _ => (ulong)GetCode(GetType(0)),
			_ => null,
		};
	}

	private static NotPossibleException Unknown()
	{
		return new NotPossibleException("the name of a constructed type");
	}

	private static ulong Answer(bool value)
	{
		return value ? 1UL : 0;
	}

	private WitnessType GetType(int index)
	{
		ulong address = machine.GetArgument(index);
		return address != 0 ? structures.GetTypeOfObject(machine.Memory, address) : throw new ManagedException(structures.NewException("NullReferenceException"));
	}

	private Il2CppTypeDefinition GetDefinition(int index)
	{
		return GetType(index).Definition ?? throw Unknown();
	}

	private WitnessType[] ReadTypes(int index)
	{
		ulong list = machine.GetArgument(index);
		int length = RuntimeStructures.ReadLength(machine.Memory, list);
		return [.. Enumerable.Range(0, length).Select(i => structures.GetTypeOfObject(machine.Memory, machine.Memory.ReadNumber(list + (uint)(RuntimeStructures.ArrayHeaderSize + i * sizeof(ulong)), sizeof(ulong))))];
	}

	private ulong CreateList(WitnessType[] items, WitnessType element)
	{
		ulong result = structures.NewArray(Types.GetArray(element), items.Length);
		for (int i = 0; i < items.Length; i++)
		{
			machine.Memory.WriteNumber(result + (uint)(RuntimeStructures.ArrayHeaderSize + i * sizeof(ulong)), sizeof(ulong), structures.GetTypeObject(items[i]));
		}
		return result;
	}

	private ulong Create(WitnessType type)
	{
		if (type.IsValueType)
		{
			return structures.NewObject(type);
		}
		structures.Construct(type);
		ulong result = structures.NewObject(type);
		WitnessMethod constructor = Types.FindMethod(type, ".ctor", 0) ?? throw new NotPossibleException("an object without a constructor", type.Name);
		if (constructor.Address == 0)
		{
			throw new NotPossibleException("a method without machine code", constructor.ToString());
		}
		machine.Call(constructor.Address, (result, false), (structures.GetMethodInfo(constructor), false));
		return result;
	}

	private ulong BoxNumber()
	{
		WitnessType type = GetType(0);
		ulong result = structures.NewObject(type);
		machine.Memory.WriteNumber(result + WitnessType.HeaderSize, type.Size, machine.GetArgument(1));
		return result;
	}

	private static string GetName(WitnessType type)
	{
		return type.Definition is { Name: { } name } ? name : type.IsArray && type.Number == 1 ? $"{GetName(type.Element!)}[]" : throw Unknown();
	}

	private static TypeCode GetCode(WitnessType type)
	{
		return type.Underlying.Kind switch
		{
			Il2CppTypeEnum.IL2CPP_TYPE_BOOLEAN => TypeCode.Boolean,
			Il2CppTypeEnum.IL2CPP_TYPE_CHAR => TypeCode.Char,
			Il2CppTypeEnum.IL2CPP_TYPE_I1 => TypeCode.SByte,
			Il2CppTypeEnum.IL2CPP_TYPE_U1 => TypeCode.Byte,
			Il2CppTypeEnum.IL2CPP_TYPE_I2 => TypeCode.Int16,
			Il2CppTypeEnum.IL2CPP_TYPE_U2 => TypeCode.UInt16,
			Il2CppTypeEnum.IL2CPP_TYPE_I4 => TypeCode.Int32,
			Il2CppTypeEnum.IL2CPP_TYPE_U4 => TypeCode.UInt32,
			Il2CppTypeEnum.IL2CPP_TYPE_I8 => TypeCode.Int64,
			Il2CppTypeEnum.IL2CPP_TYPE_U8 => TypeCode.UInt64,
			Il2CppTypeEnum.IL2CPP_TYPE_R4 => TypeCode.Single,
			Il2CppTypeEnum.IL2CPP_TYPE_R8 => TypeCode.Double,
			Il2CppTypeEnum.IL2CPP_TYPE_STRING => TypeCode.String,
			_ => type.Name switch
			{
				"System.Decimal" => TypeCode.Decimal,
				"System.DateTime" => TypeCode.DateTime,
				"System.DBNull" => TypeCode.DBNull,
				_ => TypeCode.Object,
			},
		};
	}
}
