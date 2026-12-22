using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Finds the type that a variable for some values should have.
/// </summary>
/// <remarks>
/// For numbers this is only a hint that makes the generated code nicer. For references it is the static type that everything after
/// this point relies on, so every value must be one of that type.
/// </remarks>
internal static class ValueTypes
{
	/// <summary>
	/// How many operations deep to look for the type of a number.
	/// </summary>
	private const int MaximumDepth = 4;

	/// <summary>
	/// The type of a value, or null if nothing tells it.
	/// </summary>
	public static ManagedType? Find(ManagedModel model, Term value)
	{
		return Find(model, value, 0);
	}

	/// <summary>
	/// The most special type that all objects of two types have.
	/// </summary>
	public static ManagedType GetCommonType(ManagedModel model, ManagedType a, ManagedType b)
	{
		if (model.IsAssignable(b, a))
		{
			return a;
		}
		for (ManagedType? type = a; type is not null; type = model.GetBaseType(type))
		{
			if (model.IsAssignable(a, type) && model.IsAssignable(b, type))
			{
				return type;
			}
		}
		return model.IsAssignable(a, b) ? b : model.ObjectType;
	}

	private static ManagedType? Find(ManagedModel model, Term value, int depth)
	{
		if (StaticTypes.Find(model, value) is { } type)
		{
			return type;
		}
		if (depth > MaximumDepth)
		{
			return null;
		}
		switch (value.Kind)
		{
			case TermKind.ConvertSignedToFloat or TermKind.ConvertFloat or (>= TermKind.FloatAdd and <= TermKind.FloatSquareRoot):
				return model.GetManagedType(value.Width == 32 ? model.Context.CorLibTypeFactory.Single : model.Context.CorLibTypeFactory.Double);
			case TermKind.IfThenElse:
				return FindInteger(model, [value.Arguments[1], value.Arguments[2]], depth);
			case TermKind.ShiftLeft or TermKind.ShiftRight or TermKind.ShiftRightSigned:
				return FindInteger(model, [value.Arguments[0]], depth);
			case >= TermKind.Linear and <= TermKind.Xor:
				return FindInteger(model, value.Arguments, depth);
			default:
				return value.Width == 1 ? model.GetManagedType(model.Context.CorLibTypeFactory.Boolean) : null;
		}
	}

	/// <summary>
	/// The type of all operands that have one, if it is a plain number. An enum plus a number is no longer an enum.
	/// </summary>
	private static ManagedType? FindInteger(ManagedModel model, IEnumerable<Term> operands, int depth)
	{
		ManagedType? result = null;
		foreach (Term operand in operands)
		{
			if (Find(model, operand, depth + 1) is { } type)
			{
				if (type.Width != operand.Width || type.IsReference || type.IsBoolean || type.IsEnum || (result is not null && result != type))
				{
					return null;
				}
				result = type;
			}
		}
		return result;
	}
}
