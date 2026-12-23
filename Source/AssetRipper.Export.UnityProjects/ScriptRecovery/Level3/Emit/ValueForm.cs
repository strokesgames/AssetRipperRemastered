using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// A form in which code uses the return value of a method after the native compiler has put the method into it.
/// </summary>
/// <param name="Form">The term that the code has.</param>
/// <param name="Leaf">The number of the part if the method returns a structure and this is one part of it, or -1.</param>
/// <param name="IsOpposite">Whether the code has the opposite of a <see cref="bool"/>.</param>
internal readonly record struct ValueForm(Term Form, int Leaf, bool IsOpposite)
{
	/// <summary>
	/// All forms of a value: the value itself, for a <see cref="bool"/> its bit and the opposite, and the parts of a structure that come
	/// from memory or from a call. The other parts could be from anywhere.
	/// </summary>
	public static IEnumerable<ValueForm> GetAll(Term value)
	{
		if (value.Kind is not TermKind.Aggregate)
		{
			return GetScalarForms(value, -1);
		}
		IEnumerable<ValueForm> parts = value.Arguments.SelectMany((part, i) => IsComputed(part) ? GetScalarForms(part, i) : []);
		return parts.Prepend(new ValueForm(value, -1, false));
	}

	/// <summary>
	/// Whether a value comes from memory or from a call. Everything else would be the same without the method.
	/// </summary>
	public static bool IsComputed(Term value)
	{
		return value.Kind is TermKind.Load or TermKind.Result or TermKind.ArrayLength || TermLeaves.GetOperands(value).ToArray().Any(IsComputed);
	}

	/// <summary>
	/// What the code has in terms of the return value of a call.
	/// </summary>
	/// <param name="terms">The factory of the code.</param>
	/// <param name="types">The parts of structures.</param>
	/// <param name="result">The return value.</param>
	/// <param name="type">Its type.</param>
	public Term Apply(TermFactory terms, ITypeLayout? types, Term result, ManagedType type)
	{
		Term value = result;
		if (Leaf >= 0)
		{
			ImmutableArray<LayoutLeaf> leaves = types?.GetLeaves(type) ?? throw new StubException(StubReason.UnknownTypeLayout, type.ToString());
			value = terms.Member(result, Leaf, leaves[Leaf].Type);
		}
		value = Form.Width == value.Width ? value : terms.Truncate(value, Form.Width);
		return IsOpposite ? terms.Not(value) : value;
	}

	private static IEnumerable<ValueForm> GetScalarForms(Term value, int leaf)
	{
		if (value is not { Kind: TermKind.ZeroExtend, Arguments: [{ Width: 1 } bit] })
		{
			yield return new ValueForm(value, leaf, false);
			yield break;
		}
		yield return new ValueForm(bit, leaf, false);
		if (bit.Kind is TermKind.Not)
		{
			yield return new ValueForm(bit.Arguments[0], leaf, true);
		}
	}
}
