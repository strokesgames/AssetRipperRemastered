using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// The variables of the frame that a call can change.
/// </summary>
/// <remarks>
/// A method can only reach a variable of its caller through an argument, and it cannot keep the address in an object. What it returns
/// can lead to the variable, though. So a call that gets such a value may change every variable.
/// </remarks>
internal sealed class VariableUse
{
	private readonly ImmutableArray<int> variables;

	/// <summary>
	/// Whether the step gets an address of which nobody knows where it leads, or something that can contain one.
	/// </summary>
	public bool IsUnknown { get; }

	/// <summary>
	/// The use of a step that gets no address.
	/// </summary>
	public static VariableUse None { get; } = new([], false);

	private VariableUse(ImmutableArray<int> variables, bool isUnknown)
	{
		this.variables = variables;
		IsUnknown = isUnknown;
	}

	/// <summary>
	/// Whether the step can change a variable.
	/// </summary>
	public bool CanChange(int variable)
	{
		return IsUnknown || variables.Contains(variable);
	}

	/// <summary>
	/// Looks through the arguments of a call.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="arguments">All arguments.</param>
	/// <param name="first">The number of the first one that counts.</param>
	public static VariableUse Find(ManagedMethod method, ImmutableArray<Term> arguments, int first = 0)
	{
		ImmutableArray<int>.Builder? found = null;
		for (int i = first; i < arguments.Length; i++)
		{
			ManagedType type = method.ArgumentTypes[i];
			if (type.Kind is ManagedTypeKind.ByReference && !AddressHolders.CanHold(type.ElementType))
			{
				Term root = GetRoot(arguments[i]);
				if (root.Kind is TermKind.VariableAddress)
				{
					(found ??= ImmutableArray.CreateBuilder<int>()).Add((int)root.Value);
					continue;
				}
				if (root.Kind is TermKind.Argument or TermKind.FieldAddress or TermKind.ElementAddress)
				{
					continue;
				}
			}
			else if (!AddressHolders.CanHold(type) && type.Kind is not ManagedTypeKind.Pointer)
			{
				continue;
			}
			return new VariableUse([], true);
		}
		return found is null ? None : new VariableUse(found.ToImmutable(), false);
	}

	/// <summary>
	/// The number of the variable in which an address lies, or null if it is none of the frame.
	/// </summary>
	public static int? FindVariable(Term address)
	{
		Term root = GetRoot(address);
		return root.Kind is TermKind.VariableAddress ? (int)root.Value : null;
	}

	/// <summary>
	/// Where the memory of an address comes from: the variable, element, by-reference, or field of an object that holds the location.
	/// </summary>
	private static Term GetRoot(Term address)
	{
		while (address.Kind is TermKind.FieldAddress && address.Tag is ManagedField { IsStatic: false, Owner.Kind: not ManagedTypeKind.Reference })
		{
			address = address.Arguments[0];
		}
		return address;
	}
}
