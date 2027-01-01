using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// An object that generated code builds on its own stack from a structure: the class, a lock that is no address, and behind them a copy of
/// the value.
/// </summary>
/// <remarks>
/// IL creates an object there, or it calls a method of an interface on the variable itself, with the prefix <c>constrained.</c>. A
/// <c>foreach</c> loop does that with the <c>Dispose</c> of an enumerator that is a structure. The code copies the value back behind the
/// call, because the method can have changed it.
/// </remarks>
internal static class StackBox
{
	/// <summary>
	/// The type of the value, or null if there is no such object at an address.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="state">The state in which somebody gets the address.</param>
	/// <param name="address">The address.</param>
	public static ManagedType? FindType(TermFactory terms, NativeState state, Term address)
	{
		return NativeState.GetStackOffset(address) is { } offset && state.Frame.FindVariable(offset, 1) is null
			&& state.Frame.Load(terms, offset, sizeof(ulong)) is { Kind: TermKind.TypeHandle, Tag: ManagedType { IsValueType: true, IsNullable: false } type }
			&& state.Frame.Load(terms, offset + sizeof(ulong), sizeof(ulong)) is { IsConstant: true } monitor && monitor.Value == ulong.MaxValue
				? type
				: null;
	}

	/// <summary>
	/// The method with which a structure implements the one of an interface, or null if that is not certain or if the source cannot name it.
	/// </summary>
	/// <param name="model">The model of the game.</param>
	/// <param name="type">The structure.</param>
	/// <param name="method">The method of the interface.</param>
	public static ManagedMethod? FindImplementation(ManagedModel model, ManagedType type, ManagedMethod method)
	{
		string name = method.Definition.Name!.Value;
		if (type.Definition is not { } definition || !model.GetInterfaces(type).Contains(method.Owner) || definition.MethodImplementations.Any(i => i.Declaration?.Name == name))
		{
			return null;
		}
		ManagedMethod? result = null;
		foreach (MethodDefinition candidate in definition.Methods.Where(m => m is { IsVirtual: true, IsStatic: false, GenericParameters.Count: 0 }))
		{
			string candidateName = candidate.Name!.Value;
			if (candidateName.EndsWith($".{name}", StringComparison.Ordinal))
			{
				// The type has a second method for one of its interfaces, and the name does not say for which.
				return null;
			}
			if (candidateName == name
				&& model.GetManagedMethod(type, candidate, []) is { } implementation
				&& implementation.ReturnType == method.ReturnType
				&& implementation.ArgumentTypes.AsSpan()[1..].SequenceEqual(method.ArgumentTypes.AsSpan()[1..]))
			{
				result = implementation;
			}
		}
		return result;
	}
}
