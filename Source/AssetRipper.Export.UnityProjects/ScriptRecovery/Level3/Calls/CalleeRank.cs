using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// The place of a method in the fixed order in which one of several methods with the same code is taken.
/// </summary>
/// <remarks>
/// The order never decides about what a recovered method does. It prefers what a reader expects: a method of the object that is passed,
/// then one that is close to the caller, then one with the usual types.
/// </remarks>
/// <param name="Receiver">0 for a method of an object whose type is known, 1 for a method that takes something, 2 for one that takes nothing.</param>
/// <param name="Conversions">The number of objects that are passed as one of a base type.</param>
/// <param name="Distance">How far the type of the method is from the caller.</param>
/// <param name="Generics">The number of generic arguments.</param>
/// <param name="UnusualTypes">The number of parameters and results with a type that only some languages have, for example <see cref="uint"/>.</param>
internal readonly record struct CalleeRank(int Receiver, int Conversions, int Distance, int Generics, int UnusualTypes) : IComparable<CalleeRank>
{
	/// <summary>
	/// Ranks a method.
	/// </summary>
	/// <param name="model">The types.</param>
	/// <param name="caller">The method that contains the call.</param>
	/// <param name="method">The method that may be called.</param>
	/// <param name="arguments">What the caller passes.</param>
	public static CalleeRank Create(ManagedModel model, ManagedMethod caller, ManagedMethod method, ImmutableArray<Term> arguments)
	{
		int receiver = method.HasThis && StaticTypes.Find(model, arguments[0]) is not null ? 0 : arguments.Length > 0 ? 1 : 2;
		int conversions = arguments.Zip(method.ArgumentTypes).Count(a => a.Second.Kind is ManagedTypeKind.Reference && StaticTypes.Find(model, a.First) is { } type && type != a.Second);
		int unusual = method.ArgumentTypes.Append(method.ReturnType).Count(IsUnusual);
		return new CalleeRank(receiver, conversions, GetDistance(model, caller.Owner, method.Owner), method.GenericArguments.Length + method.Owner.GenericArguments.Length, unusual);
	}

	/// <inheritdoc/>
	public int CompareTo(CalleeRank other)
	{
		return (Receiver, Conversions, Distance, Generics, UnusualTypes).CompareTo((other.Receiver, other.Conversions, other.Distance, other.Generics, other.UnusualTypes));
	}

	private static int GetDistance(ManagedModel model, ManagedType from, ManagedType to)
	{
		if (from.Definition is not { } caller || to.Definition is not { } owner)
		{
			return int.MaxValue;
		}
		for (TypeDefinition? outer = caller; outer is not null; outer = outer.DeclaringType)
		{
			if (outer == owner)
			{
				return 0;
			}
		}
		if (to != model.ObjectType && model.IsAssignable(from, to))
		{
			return 1;
		}
		if (caller.DeclaringModule == owner.DeclaringModule)
		{
			return GetNamespace(caller) == GetNamespace(owner) ? 2 : 3;
		}
		return IsPartOfPlatform(owner) ? 4 : 5;
	}

	private static string? GetNamespace(TypeDefinition type)
	{
		while (type.DeclaringType is { } outer)
		{
			type = outer;
		}
		return type.Namespace?.Value;
	}

	/// <summary>
	/// Whether a type comes with .NET or with Unity, so that every script can use it.
	/// </summary>
	private static bool IsPartOfPlatform(TypeDefinition type)
	{
		string? name = type.DeclaringModule?.Assembly?.Name?.Value;
		return name is not null
			&& (name is "mscorlib" or "netstandard" or "System" || name.StartsWith("System.", StringComparison.Ordinal) || name.StartsWith("UnityEngine", StringComparison.Ordinal));
	}

	/// <summary>
	/// Whether a type is a number that the common rules of .NET languages leave out.
	/// </summary>
	private static bool IsUnusual(ManagedType type)
	{
		return type is { Kind: ManagedTypeKind.Integer, IsEnum: false, Definition: { Namespace.Value: "System", Name.Value: { } name } } && name is "SByte" or "UInt16" or "UInt32" or "UInt64" or "UIntPtr";
	}
}
