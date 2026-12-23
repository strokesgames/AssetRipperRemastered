using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// How the code of an <c>extern</c> method finds its function in a native library.
/// </summary>
/// <param name="Method">The method.</param>
/// <param name="Variable">The address of the variable that keeps the pointer. Every method has one of its own.</param>
/// <param name="Resolver">The function of the runtime that finds it.</param>
/// <param name="Request">What the runtime is told about the function: the parts of <see cref="LibraryFunctionLookup.RequestParts"/>.</param>
internal sealed record LibraryFunction(ManagedMethod Method, ulong Variable, ulong Resolver, ImmutableArray<ulong> Request)
{
	/// <summary>
	/// Whether another lookup finds the same function in the same way.
	/// </summary>
	public bool IsSameAs(LibraryFunction other)
	{
		return Method == other.Method && Variable == other.Variable && Resolver == other.Resolver && Request.AsSpan().SequenceEqual(other.Request.AsSpan());
	}
}
