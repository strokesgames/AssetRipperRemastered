using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// A part of a <see cref="JoinedText"/>.
/// </summary>
/// <param name="Literal">The text, or null if the part is a value.</param>
/// <param name="Value">The value, or null if the part is a text.</param>
/// <param name="Type">The type of a value that is turned into a text, or null if the value is a text already.</param>
/// <param name="Format">What stands behind the number in a format string, such as <c>:F2</c>, or an empty text.</param>
internal sealed record TextPart(string? Literal, Term? Value, ManagedType? Type, string Format)
{
	/// <summary>
	/// The text of a value. A compiler turns a character that it knows into a text itself, and does not need a <see cref="Nullable{T}"/> for
	/// a value that is always there.
	/// </summary>
	public static TextPart Create(Term value, ManagedType type, string format)
	{
		if (type.IsNullable && type.GenericArguments is [ManagedType inner] && value is { Kind: TermKind.Aggregate, Arguments.Length: 2 })
		{
			int flag = NullableParts.GetFlagPosition(type, 2);
			if (value.Arguments[flag] is { IsConstant: true } hasValue && (!hasValue.IsZero || format.Length == 0))
			{
				return hasValue.IsZero ? new TextPart("", null, null, "") : Create(value.Arguments[1 - flag], inner, format);
			}
		}
		return value.IsConstant && format.Length == 0 && type.Definition is { Namespace.Value: "System", Name.Value: nameof(Char) }
			? new TextPart(((char)value.Value).ToString(), null, null, "")
			: new TextPart(null, value, type, format);
	}
}
