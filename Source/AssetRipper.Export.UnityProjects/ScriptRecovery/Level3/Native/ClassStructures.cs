using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Reads the classes of objects, and finds out what comparing them says about the objects.
/// </summary>
/// <remarks>
/// <para>
/// IL2CPP writes most type tests into the method. A sealed class is compared directly. For any other class, every class knows its
/// ancestors: a table from <see cref="object"/> to itself and the length of it. An object is an instance of a class if the table of its
/// own class has that class at the position where the other class has itself.
/// </para>
/// <para>
/// Unboxing compares the element classes, which for an enum is that of the underlying type.
/// </para>
/// <para>
/// Stateless and safe to share between threads.
/// </para>
/// </remarks>
internal static class ClassStructures
{
	private const int PointerSize = 8;

	/// <summary>
	/// Reads a field of a class.
	/// </summary>
	/// <param name="layout">The offsets.</param>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="target">The class: a constant one, or that of an object.</param>
	/// <param name="offset">The offset in it.</param>
	/// <param name="width">The number of bits that are read.</param>
	/// <returns>The value, or null if this class does not know it.</returns>
	public static Term? TryLoad(IRuntimeLayout layout, TermFactory terms, Term target, int offset, int width)
	{
		object? subject = target switch
		{
			{ Kind: TermKind.TypeHandle } => target.Tag,
			{ Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.ObjectClass } value } => value.Subject,
			_ => null,
		};
		if (subject is null)
		{
			return null;
		}
		bool isConstant = target.Kind is TermKind.TypeHandle;
		if (width == 8 && Is(RuntimeOffset.ClassTypeHierarchyDepth))
		{
			return Create(isConstant ? RuntimeValueKind.ClassDepth : RuntimeValueKind.ObjectClassDepth);
		}
		if (width == 64 && Is(RuntimeOffset.ClassElementClass))
		{
			return Create(isConstant ? RuntimeValueKind.ElementClass : RuntimeValueKind.ObjectElementClass);
		}
		return width == 64 && !isConstant && Is(RuntimeOffset.ClassTypeHierarchy) ? Create(RuntimeValueKind.ObjectHierarchy) : null;

		bool Is(RuntimeOffset field)
		{
			return layout.TryGet(field, out int known) && known == offset;
		}

		Term Create(RuntimeValueKind kind)
		{
			return terms.Runtime(new RuntimeValue(kind, subject), width);
		}
	}

	/// <summary>
	/// Reads the ancestor of the class of an object at the depth of a constant class: <c>table[depth - 1]</c>.
	/// </summary>
	/// <returns>The ancestor, or null if the address is something else.</returns>
	public static Term? TryLoadAncestor(TermFactory terms, Term address, int width)
	{
		if (width != 64 || address is not { Kind: TermKind.Linear, Arguments: [Term a, Term b] } || TermFactory.ToSigned(address.Value, 64) != -PointerSize)
		{
			return null;
		}
		(Term table, Term depth, UInt128 tableFactor, UInt128 depthFactor) = a.Kind is TermKind.Runtime
			? (a, b, address.Factors[0], address.Factors[1])
			: (b, a, address.Factors[1], address.Factors[0]);
		return tableFactor == UInt128.One && depthFactor == (UInt128)PointerSize
			&& table is { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.ObjectHierarchy, Subject: Term reference } }
			&& depth is { Kind: TermKind.ZeroExtend, Arguments: [{ Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.ClassDepth, Subject: ManagedType type } }] }
			? terms.Runtime(new RuntimeValue(RuntimeValueKind.ObjectAncestor, (reference, type)), 64)
			: null;
	}

	/// <summary>
	/// Replaces a comparison of classes by what it says about the object.
	/// </summary>
	/// <remarks>
	/// The generated code only reads the ancestor after it has compared the depths, so the entry exists.
	/// </remarks>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="condition">The condition.</param>
	/// <returns>The same condition if it is no such comparison.</returns>
	public static Term Interpret(TermFactory terms, Term condition)
	{
		if (!condition.Contains(TermContents.RuntimeValue))
		{
			return condition;
		}
		if (condition.Kind is TermKind.Not)
		{
			return terms.Not(Interpret(terms, condition.Arguments[0]));
		}
		if (condition is not { Kind: TermKind.Equal, Arguments: [Term a, Term b] })
		{
			return condition;
		}
		return Interpret(terms, a, b) ?? Interpret(terms, b, a) ?? condition;
	}

	/// <summary>
	/// Whether a condition is that the class of an object is less deep than a constant class, which means that the object is no
	/// instance of it.
	/// </summary>
	public static bool IsTooShallow(Term condition, [NotNullWhen(true)] out Term? reference, [NotNullWhen(true)] out ManagedType? type)
	{
		if (condition is { Kind: TermKind.LessUnsigned, Arguments: [{ Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.ObjectClassDepth, Subject: Term found } },
			{ Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.ClassDepth, Subject: ManagedType target } }] })
		{
			reference = found;
			type = target;
			return true;
		}
		reference = null;
		type = null;
		return false;
	}

	private static Term? Interpret(TermFactory terms, Term ofObject, Term constant)
	{
		if (ofObject is not { Kind: TermKind.Runtime, Tag: RuntimeValue value })
		{
			return null;
		}
		return (value.Kind, value.Subject, constant) switch
		{
			(RuntimeValueKind.ObjectClass, Term reference, { Kind: TermKind.TypeHandle, Tag: ManagedType { IsExact: true } type }) => terms.IsInstance(reference, type),
			(RuntimeValueKind.ObjectAncestor, (Term reference, ManagedType target), { Kind: TermKind.TypeHandle, Tag: ManagedType type }) when target == type => terms.IsInstance(reference, type),
			(RuntimeValueKind.ObjectElementClass, Term reference, { Kind: TermKind.Runtime, Tag: RuntimeValue { Kind: RuntimeValueKind.ElementClass, Subject: ManagedType { IsValueType: true } type } }) => terms.IsBoxed(reference, type),
			_ => null,
		};
	}
}
