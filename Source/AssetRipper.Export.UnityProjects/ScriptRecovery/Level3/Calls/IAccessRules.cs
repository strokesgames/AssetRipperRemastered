using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// Whether C# code in a method may name a member.
/// </summary>
/// <remarks>
/// Produced by the calls part. Consumed by the planner, which must not generate a body that does not compile, and by the checker.
/// The native compiler inlines across all boundaries, so machine code often uses members that the source could not.
/// </remarks>
internal interface IAccessRules
{
	/// <summary>
	/// Whether a method may name a type, including its generic arguments and enclosing types.
	/// </summary>
	bool CanAccess(ManagedMethod from, ManagedType type);

	/// <summary>
	/// Whether a method may use a field.
	/// </summary>
	/// <param name="from">The method.</param>
	/// <param name="field">The field.</param>
	/// <param name="receiver">The static type of the object, which decides about protected members, or null for a static field.</param>
	bool CanAccess(ManagedMethod from, ManagedField field, ManagedType? receiver);

	/// <summary>
	/// Whether a method may call another one.
	/// </summary>
	/// <param name="from">The calling method.</param>
	/// <param name="method">The called method.</param>
	/// <param name="receiver">The static type of <c>this</c>, which decides about protected members, or null for a static method.</param>
	bool CanAccess(ManagedMethod from, ManagedMethod method, ManagedType? receiver);

	/// <summary>
	/// Whether the source could not name a field although access rules allow it, for example a backing field.
	/// </summary>
	/// <remarks>
	/// Methods that the compiler generated itself may use such members.
	/// </remarks>
	bool IsCompilerGenerated(ManagedMethod from, ManagedField field);

	/// <summary>
	/// Whether the source could not name a method although access rules allow it, for example a method of a closure class.
	/// </summary>
	/// <remarks>
	/// Methods that the compiler generated itself may use such members.
	/// </remarks>
	bool IsCompilerGenerated(ManagedMethod from, ManagedMethod method);

	/// <summary>
	/// Whether a method is a lambda expression in the source of another one, which can create a delegate for it but not call it.
	/// </summary>
	bool IsLambda(ManagedMethod from, ManagedMethod method);

	/// <summary>
	/// Whether a static field belongs to the lambda expressions without variables in the source of a method. No source can name it, but the
	/// IL of such an expression uses it.
	/// </summary>
	bool IsLambdaCache(ManagedMethod from, ManagedField field)
	{
		return false;
	}
}
