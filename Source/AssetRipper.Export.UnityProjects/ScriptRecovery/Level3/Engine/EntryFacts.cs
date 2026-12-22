using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// What holds when a method starts, without looking at its code.
/// </summary>
/// <remarks>
/// These are the only facts that the entry block of a <see cref="LiftedMethod"/> may state. The lifter and the checker both take them
/// from here.
/// </remarks>
internal static class EntryFacts
{
	/// <summary>
	/// The references that are not null: <c>this</c> of a class.
	/// </summary>
	/// <remarks>
	/// C# never calls an instance method on null, and IL2CPP leaves out the check in the method for the same reason.
	/// </remarks>
	public static ImmutableArray<Term> GetNonNull(ManagedMethod method, TermFactory terms)
	{
		return method.HasThis && method.ArgumentTypes[0].Kind is ManagedTypeKind.Reference ? [terms.Argument(0, method.ArgumentTypes[0])] : [];
	}

	/// <summary>
	/// The classes whose static constructor has run: the method's own type, if calling the method is what runs it.
	/// </summary>
	/// <remarks>
	/// The static constructor of a type that is not marked <c>beforefieldinit</c> runs before a static method or a constructor of the
	/// type starts. In IL2CPP the caller does that, or the function that allocates the object. The method itself checks again where it
	/// uses a static field, and that check can never do anything that IL would show.
	/// </remarks>
	public static ImmutableArray<ManagedType> GetInitializedClasses(ManagedMethod method)
	{
		return method.Owner is { HasStaticConstructor: true, Definition.IsBeforeFieldInit: false } && (method.IsStatic || method.IsInstanceConstructor)
			? [method.Owner]
			: [];
	}
}
