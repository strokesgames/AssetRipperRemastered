using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// The members of the game itself.
/// </summary>
internal sealed class ModelMembers : IIlMembers
{
	private readonly ManagedModel model;

	public ModelMembers(ManagedModel model)
	{
		this.model = model;
	}

	public ManagedType GetType(ITypeDefOrRef type, ManagedMethod context)
	{
		return model.GetManagedType(type, context);
	}

	public ManagedType GetType(TypeSignature type, ManagedMethod context)
	{
		return model.GetManagedType(type, context);
	}

	public ManagedField GetField(IFieldDescriptor field, ManagedMethod context)
	{
		return model.GetManagedField(field, context);
	}

	public ManagedMethod GetMethod(IMethodDescriptor method, ManagedMethod context)
	{
		return model.GetManagedMethod(method, context);
	}
}
