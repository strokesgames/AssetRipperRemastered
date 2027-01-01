using LibCpp2IL.Metadata;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// A method of the game. There is only one object for each method and each choice of generic arguments.
/// </summary>
internal sealed class WitnessMethod
{
	private const int InternalCallMark = 0x1000;
	private const int VirtualMark = 0x40;
	private const int AbstractMark = 0x400;

	/// <summary>
	/// What the metadata says.
	/// </summary>
	public Il2CppMethodDefinition Definition { get; }

	/// <summary>
	/// The type that declares it.
	/// </summary>
	public WitnessType Owner { get; }

	/// <summary>
	/// The arguments of a generic method.
	/// </summary>
	public WitnessType[] Arguments { get; }

	/// <summary>
	/// The types of its parameters, without the object that it runs on.
	/// </summary>
	public WitnessType[] Parameters { get; }

	/// <summary>
	/// The type of its result.
	/// </summary>
	public WitnessType Result { get; }

	/// <summary>
	/// The address of its machine code, or 0.
	/// </summary>
	public ulong Address { get; }

	/// <summary>
	/// The name.
	/// </summary>
	public string Name => Definition.Name ?? "";

	/// <summary>
	/// The name of its type and its own name.
	/// </summary>
	public string FullName => $"{Owner.Name}::{Name}";

	/// <summary>
	/// Whether it does not run on an object.
	/// </summary>
	public bool IsStatic => Definition.IsStatic;

	/// <summary>
	/// Whether it is a function of the engine or the runtime.
	/// </summary>
	public bool IsInEngine => (Definition.iflags & InternalCallMark) != 0;

	/// <summary>
	/// Whether another type can have its own code for it.
	/// </summary>
	public bool IsVirtual => (Definition.flags & VirtualMark) != 0;

	/// <summary>
	/// Whether it has no code.
	/// </summary>
	public bool IsAbstract => (Definition.flags & AbstractMark) != 0;

	/// <param name="definition">What the metadata says.</param>
	/// <param name="owner">The type that declares it.</param>
	/// <param name="arguments">The arguments of a generic method.</param>
	/// <param name="parameters">The types of its parameters.</param>
	/// <param name="result">The type of its result.</param>
	/// <param name="address">The address of its machine code, or 0.</param>
	public WitnessMethod(Il2CppMethodDefinition definition, WitnessType owner, WitnessType[] arguments, WitnessType[] parameters, WitnessType result, ulong address)
	{
		Definition = definition;
		Owner = owner;
		Arguments = arguments;
		Parameters = parameters;
		Result = result;
		Address = address;
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		string arguments = Arguments.Length == 0 ? "" : $"<{string.Join(", ", Arguments.Select(a => a.Name))}>";
		return $"{Result} {FullName}{arguments}({string.Join(", ", Parameters.Select(p => p.Name))})";
	}
}
