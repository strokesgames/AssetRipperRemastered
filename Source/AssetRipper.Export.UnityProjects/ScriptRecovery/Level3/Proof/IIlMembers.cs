using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// Finds the members that the operands of IL instructions name.
/// </summary>
/// <remarks>
/// The checker uses <see cref="ModelMembers"/>. The comparison with a build of the same source has two sets of metadata and gives
/// both bodies the members of one of them. A member that cannot be found is a <see cref="StubException"/>.
/// </remarks>
internal interface IIlMembers
{
	/// <summary>
	/// The type that an operand names.
	/// </summary>
	/// <param name="type">The operand.</param>
	/// <param name="context">The method that contains the instruction, whose generic arguments replace generic parameters.</param>
	ManagedType GetType(ITypeDefOrRef type, ManagedMethod context);

	/// <summary>
	/// The type of a local variable.
	/// </summary>
	/// <param name="type">The signature.</param>
	/// <param name="context">The method that contains the variable.</param>
	ManagedType GetType(TypeSignature type, ManagedMethod context);

	/// <summary>
	/// The field that an operand names.
	/// </summary>
	/// <param name="field">The operand.</param>
	/// <param name="context">The method that contains the instruction.</param>
	ManagedField GetField(IFieldDescriptor field, ManagedMethod context);

	/// <summary>
	/// The method that an operand names.
	/// </summary>
	/// <param name="method">The operand.</param>
	/// <param name="context">The method that contains the instruction.</param>
	ManagedMethod GetMethod(IMethodDescriptor method, ManagedMethod context);
}
