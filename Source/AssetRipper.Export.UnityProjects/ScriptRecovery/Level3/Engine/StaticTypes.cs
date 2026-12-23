using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// Finds the managed type of a term, as far as the terms tell it.
/// </summary>
/// <remarks>
/// Consumed by the lifter, to find the field at an offset, by the callee resolver, to compare arguments with parameters, and by the
/// planner. The type is an upper bound: the object can be of a derived type.
/// </remarks>
internal static class StaticTypes
{
	/// <summary>
	/// The type of a value, or null if it is a number, null or not known.
	/// </summary>
	public static ManagedType? Find(ManagedModel model, Term term)
	{
		switch (term.Kind)
		{
			case TermKind.ZeroExtend when term.Arguments[0].Type is { IsBoolean: true } boolean:
				return boolean;
			case TermKind.StringLiteral:
				return model.StringType;
			case TermKind.FieldAddress:
				return model.GetByReferenceType(((ManagedField)term.Tag!).Type);
			case TermKind.ElementAddress or TermKind.VariableAddress:
				return model.GetByReferenceType((ManagedType)term.Tag!);
			case TermKind.BoxedValueAddress:
				return model.GetByReferenceType((ManagedType)term.Tag!);
			case TermKind.IfThenElse when term.Arguments[2].IsZero && term.Arguments[0] is { Kind: TermKind.IsInstance, Tag: ManagedType tested } test && test.Arguments[0] == term.Arguments[1]:
				// The object as an instance of the type, or null.
				return tested.Kind is ManagedTypeKind.Reference ? tested : Find(model, term.Arguments[1]);
			case TermKind.IfThenElse:
				return FindCommonType(model, term.Arguments[1], term.Arguments[2]);
			default:
				return term.Type;
		}
	}

	private static ManagedType? FindCommonType(ManagedModel model, Term whenTrue, Term whenFalse)
	{
		if (whenTrue.IsZero)
		{
			return Find(model, whenFalse);
		}
		if (whenFalse.IsZero)
		{
			return Find(model, whenTrue);
		}
		if (Find(model, whenTrue) is not { } a || Find(model, whenFalse) is not { } b)
		{
			return null;
		}
		return model.IsAssignable(a, b) ? b : model.IsAssignable(b, a) ? a : null;
	}
}
