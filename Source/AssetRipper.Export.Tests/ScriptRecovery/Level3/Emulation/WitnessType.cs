using LibCpp2IL.BinaryStructures;
using LibCpp2IL.Metadata;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// A type of the game as the metadata describes it, with the sizes and offsets that the machine code uses. There is only one object for each type.
/// </summary>
internal sealed class WitnessType
{
	/// <summary>
	/// The bytes in front of the fields of every object: its class and its lock.
	/// </summary>
	public const int HeaderSize = 16;

	private readonly WitnessTypes types;
	private WitnessField[]? fields;
	private WitnessType? parent;
	private bool hasParent;
	private (int Size, int Alignment)? instance;
	private WitnessType[]? interfaces;

	/// <summary>
	/// What kind of type it is. Classes, structures and enumerations of a generic type have the kind of their definition.
	/// </summary>
	public Il2CppTypeEnum Kind { get; }

	/// <summary>
	/// What the metadata says, or null for arrays, pointers, references and parameters of generic types.
	/// </summary>
	public Il2CppTypeDefinition? Definition { get; }

	/// <summary>
	/// The arguments of a generic type.
	/// </summary>
	public WitnessType[] Arguments { get; }

	/// <summary>
	/// The type of the elements of an array, or the type that a pointer or a reference leads to.
	/// </summary>
	public WitnessType? Element { get; }

	/// <summary>
	/// The number of dimensions of an array, or the number of a parameter of a generic type.
	/// </summary>
	public int Number { get; }

	/// <summary>
	/// The full name.
	/// </summary>
	public string Name { get; }

	/// <summary>
	/// Whether it still has parameters of a generic type or method in it.
	/// </summary>
	public bool IsOpen { get; }

	/// <summary>
	/// The name of the assembly, or null if it has none of its own.
	/// </summary>
	public string? AssemblyName => Definition is null ? Element?.AssemblyName : types.GetAssemblyName(Definition);

	/// <summary>
	/// Whether it is an array.
	/// </summary>
	public bool IsArray => Kind is Il2CppTypeEnum.IL2CPP_TYPE_SZARRAY or Il2CppTypeEnum.IL2CPP_TYPE_ARRAY;

	/// <summary>
	/// Whether it is the type of an argument that is passed by reference.
	/// </summary>
	public bool IsPlace => Kind is Il2CppTypeEnum.IL2CPP_TYPE_BYREF;

	/// <summary>
	/// Whether it is a pointer.
	/// </summary>
	public bool IsPointer => Kind is Il2CppTypeEnum.IL2CPP_TYPE_PTR or Il2CppTypeEnum.IL2CPP_TYPE_FNPTR;

	/// <summary>
	/// Whether it is a parameter of a generic type or method.
	/// </summary>
	public bool IsParameter => Kind is Il2CppTypeEnum.IL2CPP_TYPE_VAR or Il2CppTypeEnum.IL2CPP_TYPE_MVAR;

	/// <summary>
	/// Whether values are stored directly and not as the address of an object.
	/// </summary>
	public bool IsValueType => Definition?.IsValueType ?? (IsPlace || IsPointer);

	/// <summary>
	/// Whether it is an enumeration.
	/// </summary>
	public bool IsEnum => Definition?.IsEnumType ?? false;

	/// <summary>
	/// Whether it is a <see cref="Nullable{T}"/>.
	/// </summary>
	public bool IsNullable => Definition is { Name: "Nullable`1" } && Arguments.Length == 1;

	/// <summary>
	/// Whether it is an interface.
	/// </summary>
	public bool IsInterface => Definition?.IsInterface ?? false;

	/// <summary>
	/// Whether values are addresses of objects.
	/// </summary>
	public bool IsReference => !IsValueType && !IsParameter && Kind is not Il2CppTypeEnum.IL2CPP_TYPE_VOID;

	/// <summary>
	/// Whether there are no values.
	/// </summary>
	public bool IsVoid => Kind is Il2CppTypeEnum.IL2CPP_TYPE_VOID;

	/// <summary>
	/// Whether it is a number with a fraction, which other registers hold.
	/// </summary>
	public bool IsReal => Kind is Il2CppTypeEnum.IL2CPP_TYPE_R4 or Il2CppTypeEnum.IL2CPP_TYPE_R8;

	/// <summary>
	/// The type of the numbers of an enumeration. Every other type stands for itself.
	/// </summary>
	public WitnessType Underlying => IsEnum ? types.Get(Definition!.EnumUnderlyingType ?? throw new InvalidDataException($"{Name} has no numbers.")) : this;

	/// <summary>
	/// Whether it is a structure with fields, so that a value has several parts.
	/// </summary>
	public bool IsStructure => IsValueType && !IsEnum && !IsPlace && !IsPointer && !IsPrimitive;

	/// <summary>
	/// Whether it is a number, a character, a truth value or an address without a type.
	/// </summary>
	public bool IsPrimitive => Kind is >= Il2CppTypeEnum.IL2CPP_TYPE_BOOLEAN and <= Il2CppTypeEnum.IL2CPP_TYPE_R8 or Il2CppTypeEnum.IL2CPP_TYPE_I or Il2CppTypeEnum.IL2CPP_TYPE_U;

	/// <summary>
	/// The type that it extends, or null.
	/// </summary>
	public WitnessType? Parent
	{
		get
		{
			if (!hasParent)
			{
				parent = IsArray ? types.ArrayBase : Definition?.RawBaseType is { } type ? types.Bind(types.Get(type), Arguments, []) : null;
				hasParent = true;
			}
			return parent;
		}
	}

	/// <summary>
	/// The fields that it declares.
	/// </summary>
	public WitnessField[] Fields => fields ??= ReadFields();

	/// <summary>
	/// The size of an object with its header.
	/// </summary>
	public int InstanceSize => GetInstance().Size;

	/// <summary>
	/// The size of a variable of this type.
	/// </summary>
	public int Size => !IsValueType ? sizeof(ulong) : GetPrimitiveSize(Kind) is > 0 and int size ? size : InstanceSize - HeaderSize;

	/// <summary>
	/// The addresses of a variable of this type are multiples of this number.
	/// </summary>
	public int Alignment => !IsValueType ? sizeof(ulong) : GetPrimitiveSize(Kind) is > 0 and int size ? size : GetInstance().Alignment;

	/// <summary>
	/// The interfaces that it declares.
	/// </summary>
	public WitnessType[] Interfaces => interfaces ??= Definition is null ? [] : [.. Definition.RawInterfaces.Select(i => types.Bind(types.Get(i), Arguments, []))];

	/// <param name="types">All types.</param>
	/// <param name="kind">What kind of type it is.</param>
	/// <param name="definition">What the metadata says.</param>
	/// <param name="arguments">The arguments of a generic type.</param>
	/// <param name="element">The type of the elements.</param>
	/// <param name="number">The number of dimensions or of the parameter.</param>
	/// <param name="name">The full name.</param>
	public WitnessType(WitnessTypes types, Il2CppTypeEnum kind, Il2CppTypeDefinition? definition, WitnessType[] arguments, WitnessType? element, int number, string name)
	{
		this.types = types;
		Kind = kind;
		Definition = definition;
		Arguments = arguments;
		Element = element;
		Number = number;
		Name = name;
		IsOpen = IsParameter || arguments.Any(a => a.IsOpen) || element is { IsOpen: true };
	}

	/// <summary>
	/// Whether it is this type or extends it.
	/// </summary>
	public bool Extends(WitnessType other)
	{
		for (WitnessType? type = this; type is not null; type = type.Parent)
		{
			if (type == other)
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// All interfaces, those of the base types and of other interfaces included.
	/// </summary>
	public IEnumerable<WitnessType> GetAllInterfaces()
	{
		for (WitnessType? type = this; type is not null; type = type.Parent)
		{
			foreach (WitnessType direct in type.Interfaces)
			{
				yield return direct;
				foreach (WitnessType indirect in direct.GetAllInterfaces())
				{
					yield return indirect;
				}
			}
		}
	}

	/// <summary>
	/// Finds a field by its name, in this type or in one that it extends.
	/// </summary>
	public WitnessField FindField(string name)
	{
		for (WitnessType? type = this; type is not null; type = type.Parent)
		{
			if (Array.Find(type.Fields, f => f.Name == name) is { } field)
			{
				return field;
			}
		}
		throw new NotPossibleException($"field {Name}::{name}");
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		return Name;
	}

	private static int GetPrimitiveSize(Il2CppTypeEnum kind)
	{
		return kind switch
		{
			Il2CppTypeEnum.IL2CPP_TYPE_BOOLEAN or Il2CppTypeEnum.IL2CPP_TYPE_I1 or Il2CppTypeEnum.IL2CPP_TYPE_U1 => 1,
			Il2CppTypeEnum.IL2CPP_TYPE_CHAR or Il2CppTypeEnum.IL2CPP_TYPE_I2 or Il2CppTypeEnum.IL2CPP_TYPE_U2 => 2,
			Il2CppTypeEnum.IL2CPP_TYPE_I4 or Il2CppTypeEnum.IL2CPP_TYPE_U4 or Il2CppTypeEnum.IL2CPP_TYPE_R4 => 4,
			Il2CppTypeEnum.IL2CPP_TYPE_I8 or Il2CppTypeEnum.IL2CPP_TYPE_U8 or Il2CppTypeEnum.IL2CPP_TYPE_R8 or Il2CppTypeEnum.IL2CPP_TYPE_I or Il2CppTypeEnum.IL2CPP_TYPE_U
				or Il2CppTypeEnum.IL2CPP_TYPE_PTR or Il2CppTypeEnum.IL2CPP_TYPE_FNPTR or Il2CppTypeEnum.IL2CPP_TYPE_BYREF => 8,
			_ => 0,
		};
	}

	private WitnessField[] ReadFields()
	{
		if (Definition is null)
		{
			return [];
		}
		Il2CppFieldDefinition[] definitions = Definition.Fields ?? [];
		WitnessField[] result = new WitnessField[definitions.Length];
		bool?[] placed = new bool?[definitions.Length];
		for (int i = 0; i < definitions.Length; i++)
		{
			Il2CppType raw = definitions[i].RawFieldType ?? throw new InvalidDataException($"{Name} has a field without a type.");
			const uint StaticMark = 0x10;
			const uint LiteralMark = 0x40;
			bool isStatic = (raw.Attrs & StaticMark) != 0;
			bool isConstant = (raw.Attrs & LiteralMark) != 0;
			WitnessType type = types.Bind(types.Get(raw), Arguments, []);
			int offset = types.GetOffset(Definition, i, isStatic);
			if (Arguments.Length > 0 && !isConstant && offset >= 0 && !type.IsOpen)
			{
				placed[i] = isStatic;
			}
			else if (isStatic && !isConstant)
			{
				offset = RepairStaticOffset(offset, Definition.RawSizes.static_fields_size, Definition.RawSizes.thread_static_fields_size);
			}
			result[i] = new WitnessField(definitions[i], this, type, offset, isStatic, isConstant);
		}
		if (Arguments.Length > 0)
		{
			// The metadata only has the offsets of types without arguments. For the others the runtime calculates them, always in the same way.
			// The size of this type can be asked for meanwhile, so the fields are already there.
			fields = result;
			FieldPlaces.Find(placed, GetFieldStart(IsValueType, Parent), i => (result[i].Type.Size, result[i].Type.Alignment), (i, offset) => result[i] = result[i] with { Offset = offset });
		}
		return result;
	}

	/// <summary>
	/// Where the first field of a generic type can be.
	/// </summary>
	/// <remarks>
	/// A base class whose own arguments are not chosen yet has no size. Then the fields are only there to be found by name, and code that uses
	/// them chooses the arguments first.
	/// </remarks>
	/// <param name="isValueType">Whether the type is a structure.</param>
	/// <param name="parent">The base class, or null.</param>
	internal static int GetFieldStart(bool isValueType, WitnessType? parent)
	{
		return isValueType ? 0 : parent is { IsOpen: false } ? parent.InstanceSize : HeaderSize;
	}

	/// <summary>
	/// The offset of a static field, if the metadata cannot be right.
	/// </summary>
	/// <remarks>
	/// The compiler leaves tables out of the file that only have zeros, and what is read in their place are other bytes. That is the table of
	/// every type with one static field and nothing else. The size of the storage tells: a field behind its end is really at the start.
	/// </remarks>
	/// <param name="offset">The offset that was read. Negative for a field that every thread has for itself.</param>
	/// <param name="storage">The size of the storage for the static fields of the type.</param>
	/// <param name="threadStorage">The size of the storage that every thread has for itself.</param>
	internal static int RepairStaticOffset(int offset, long storage, long threadStorage)
	{
		return offset < 0 && threadStorage > 0 || offset >= 0 && offset < storage ? offset : 0;
	}

	private (int Size, int Alignment) GetInstance()
	{
		if (instance is { } known)
		{
			return known;
		}
		if (Definition is null || IsOpen)
		{
			throw new NotPossibleException("the size of an object of another kind", Name);
		}
		int alignment = IsValueType ? 1 : Parent is null ? sizeof(ulong) : Parent.GetInstance().Alignment;
		int end = IsValueType ? HeaderSize : Parent is null ? HeaderSize : Parent.InstanceSize;
		bool hasFields = false;
		foreach (WitnessField field in Fields.Where(f => !f.IsStatic))
		{
			hasFields = true;
			alignment = Math.Max(alignment, field.Type.Alignment);
			end = Math.Max(end, field.Offset + (IsValueType ? HeaderSize : 0) + Math.Max(field.Type.Size, 1));
		}
		if (!Definition.PackingSizeIsDefault && Definition.PackingSize > 0)
		{
			alignment = Math.Min(alignment, (int)Definition.PackingSize);
		}
		if (IsValueType && !hasFields)
		{
			end = HeaderSize + 1;
		}
		int size = end + alignment - 1 & -alignment;
		if (Arguments.Length == 0)
		{
			size = (int)Definition.RawSizes.instance_size;
		}
		instance = (size, alignment);
		return instance.Value;
	}
}
