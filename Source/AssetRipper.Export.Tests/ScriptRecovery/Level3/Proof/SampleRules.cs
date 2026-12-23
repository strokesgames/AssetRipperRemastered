using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Proof;

/// <summary>
/// What the checker is told about members and empty methods in tests. Everything is accessible unless a test says otherwise.
/// </summary>
internal sealed class SampleRules : IAccessRules, ICalleeSummaries
{
	/// <summary>
	/// The types, fields and methods that no method may name.
	/// </summary>
	public HashSet<object> Hidden { get; } = [];

	/// <summary>
	/// The fields and methods that only the compiler can name.
	/// </summary>
	public HashSet<object> CompilerGenerated { get; } = [];

	/// <summary>
	/// The methods that do nothing.
	/// </summary>
	public HashSet<ManagedMethod> Empty { get; } = [];

	/// <summary>
	/// What methods do whose code can be in their callers.
	/// </summary>
	public Dictionary<ManagedMethod, CalleeMeaning> Meanings { get; } = [];

	/// <summary>
	/// The static types of the receivers that were asked about, with the member. Null if nobody wants to know, which is necessary with
	/// several threads.
	/// </summary>
	public List<(object Member, ManagedType? Receiver)>? Questions { get; set; } = [];

	public SampleRules(SampleGame game)
	{
		Empty.Add(game.ObjectConstructor);
		Empty.Add(game.FindMethod("Entity", ".ctor"));
	}

	public bool CanAccess(ManagedMethod from, ManagedType type)
	{
		return !Hidden.Contains(type);
	}

	public bool CanAccess(ManagedMethod from, ManagedField field, ManagedType? receiver)
	{
		Questions?.Add((field, receiver));
		return !Hidden.Contains(field);
	}

	public bool CanAccess(ManagedMethod from, ManagedMethod method, ManagedType? receiver)
	{
		Questions?.Add((method, receiver));
		return !Hidden.Contains(method);
	}

	public bool IsCompilerGenerated(ManagedMethod from, ManagedField field)
	{
		return CompilerGenerated.Contains(field);
	}

	public bool IsCompilerGenerated(ManagedMethod from, ManagedMethod method)
	{
		return CompilerGenerated.Contains(method);
	}

	public bool IsLambda(ManagedMethod from, ManagedMethod method)
	{
		return false;
	}

	public bool IsEmpty(ManagedMethod method)
	{
		return Empty.Contains(method);
	}

	public CalleeMeaning? FindMeaning(ManagedMethod method)
	{
		return Meanings.GetValueOrDefault(method);
	}
}
