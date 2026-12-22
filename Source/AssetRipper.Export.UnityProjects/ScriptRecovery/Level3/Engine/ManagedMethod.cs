using AsmResolver.DotNet;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// A method of a particular type with particular generic arguments.
/// </summary>
/// <remarks>
/// Produced by <see cref="ManagedModel"/>, which creates one object per method and game. Immutable and safe to share between threads.
/// </remarks>
internal sealed class ManagedMethod
{
	/// <summary>
	/// The type that declares the method, with its generic arguments.
	/// </summary>
	public ManagedType Owner { get; }

	/// <summary>
	/// The definition of the method.
	/// </summary>
	public MethodDefinition Definition { get; }

	/// <summary>
	/// The generic arguments of the method itself, or an empty array.
	/// </summary>
	public ImmutableArray<ManagedType> GenericArguments { get; }

	/// <summary>
	/// The return type, in which all generic arguments are applied.
	/// </summary>
	public ManagedType ReturnType { get; }

	/// <summary>
	/// The types of the IL arguments, in the order of <c>ldarg</c>. An instance method starts with <c>this</c>, which is a
	/// reference for a class and a <see cref="ManagedTypeKind.ByReference"/> for a structure.
	/// </summary>
	public ImmutableArray<ManagedType> ArgumentTypes { get; }

	/// <summary>
	/// Whether the method has no <c>this</c>.
	/// </summary>
	public bool IsStatic => !HasThis;

	/// <summary>
	/// Whether <see cref="ArgumentTypes"/> starts with <c>this</c>.
	/// </summary>
	public bool HasThis { get; }

	/// <summary>
	/// Whether the method is an instance constructor.
	/// </summary>
	public bool IsInstanceConstructor => HasThis && Definition.IsConstructor;

	/// <summary>
	/// The name of the method in metadata.
	/// </summary>
	public string Name => Definition.Name ?? "";

	/// <summary>
	/// Whether the method still has generic parameters, or has generic arguments of its own or of its type.
	/// </summary>
	public bool IsGeneric => Owner.HasGenericParameters || !Owner.GenericArguments.IsEmpty || !GenericArguments.IsEmpty || Definition.GenericParameters.Count > 0;

	internal ManagedMethod(ManagedType owner, MethodDefinition definition, ImmutableArray<ManagedType> genericArguments, ManagedType returnType, ImmutableArray<ManagedType> argumentTypes, bool hasThis)
	{
		Owner = owner;
		Definition = definition;
		GenericArguments = genericArguments;
		ReturnType = returnType;
		ArgumentTypes = argumentTypes;
		HasThis = hasThis;
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		string arguments = GenericArguments.IsEmpty ? "" : $"<{string.Join(", ", GenericArguments)}>";
		return $"{Owner}::{Name}{arguments}({string.Join(", ", HasThis ? ArgumentTypes.RemoveAt(0) : ArgumentTypes)})";
	}
}
