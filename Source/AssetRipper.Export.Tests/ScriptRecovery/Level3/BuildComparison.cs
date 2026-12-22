using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3;

/// <summary>
/// Compares the methods of a game with those of other assemblies that have the same source.
/// </summary>
internal sealed class BuildComparison
{
	private readonly ManagedModel model;
	private readonly MemberMap map;
	private readonly BodyComparer comparer;

	/// <param name="model">The game with the recovered bodies.</param>
	/// <param name="other">The other assemblies.</param>
	public BuildComparison(ManagedModel model, ManagedFolder other)
	{
		this.model = model;
		map = new MemberMap(other.Model);
		comparer = new BodyComparer(model, other.Model);
	}

	/// <summary>
	/// The body that a method has in the other assemblies, or null if they do not have the method.
	/// </summary>
	public CilMethodBody? FindBody(MethodDefinition method)
	{
		try
		{
			return map.Find(model.GetManagedMethod(method))?.Definition.CilMethodBody;
		}
		catch (StubException)
		{
			// The signature has something that the model does not know, such as a function pointer.
			return null;
		}
	}

	/// <summary>
	/// Compares the body that a method of the game has now with another one.
	/// </summary>
	public BodyComparison Compare(MethodDefinition method, CilMethodBody other, out string? detail)
	{
		return comparer.Compare(model.GetManagedMethod(method), method.CilMethodBody!, other, out detail);
	}
}
