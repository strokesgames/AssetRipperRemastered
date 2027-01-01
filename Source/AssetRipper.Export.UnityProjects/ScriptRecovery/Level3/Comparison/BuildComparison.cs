using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// Compares the methods of a game with those of other assemblies that have the same source.
/// </summary>
internal sealed class BuildComparison
{
	private readonly ManagedModel model;
	private readonly MemberMap map;
	private readonly BodyComparer comparer;

	/// <summary>
	/// Finds the members of both builds.
	/// </summary>
	public MatchedMembers Members => comparer.Members;

	/// <inheritdoc cref="BodyComparer.UsedCode"/>
	public IReadOnlyCollection<MethodDefinition> UsedCode => comparer.UsedCode;

	/// <param name="model">The game with the recovered bodies.</param>
	/// <param name="other">The other assemblies.</param>
	/// <param name="pairs">The members that have another name in the other assemblies, or null.</param>
	/// <param name="hasKnownCode">Whether the code of a method of the other assemblies is what it really does, see <see cref="BodyComparer"/>.</param>
	/// <param name="isRecompiled">Whether the other assemblies were compiled from the decompiled source of the game, see <see cref="BodyComparer"/>.</param>
	public BuildComparison(ManagedModel model, ManagedFolder other, MemberPairs? pairs = null, Func<MethodDefinition, bool>? hasKnownCode = null, bool isRecompiled = false)
	{
		this.model = model;
		map = new MemberMap(other.Model, pairs);
		comparer = new BodyComparer(model, other.Model, map, hasKnownCode, isRecompiled);
	}

	/// <summary>
	/// The body that a method has in the other assemblies, or null if they do not have the method.
	/// </summary>
	public CilMethodBody? FindBody(MethodDefinition method)
	{
		return FindMethod(method)?.CilMethodBody;
	}

	/// <summary>
	/// The method in the other assemblies, or null if they do not have it.
	/// </summary>
	public MethodDefinition? FindMethod(MethodDefinition method)
	{
		try
		{
			return map.Find(model.GetManagedMethod(method))?.Definition;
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
		return Compare(method, other, ComparisonBudget.Full, out detail);
	}

	/// <summary>
	/// Does the same with a limited amount of work.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="other">The other body.</param>
	/// <param name="budget">The amount of work.</param>
	/// <param name="detail">What is different, or what the answer does not cover.</param>
	public BodyComparison Compare(MethodDefinition method, CilMethodBody other, ComparisonBudget budget, out string? detail)
	{
		return comparer.Compare(model.GetManagedMethod(method), method.CilMethodBody!, other, budget, out detail);
	}
}
