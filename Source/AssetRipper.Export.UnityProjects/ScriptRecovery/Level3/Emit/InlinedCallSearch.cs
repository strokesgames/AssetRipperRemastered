using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// What <see cref="InlinedCallFinder"/> has found in one method so far.
/// </summary>
/// <remarks>
/// Whenever a call was put back, or the plan failed and gets another chance, all places are looked at again. Most blocks are still the
/// same objects then, and what is found at a place depends on nothing but its block.
/// </remarks>
internal sealed class InlinedCallSearch
{
	private readonly Dictionary<(LiftedBlock Block, HiddenMember Place), InlinedCode?> codes = [];
	private readonly Dictionary<HiddenMember, BlockReads> withoutRegions = [];
	private readonly Dictionary<LiftedMethod, LiftedMethod> restored = [];

	/// <summary>
	/// The methods that the machine code calls.
	/// </summary>
	public IReadOnlySet<ManagedMethod> Calls { get; }

	public InlinedCallSearch(IReadOnlySet<ManagedMethod> calls)
	{
		Calls = calls;
	}

	/// <summary>
	/// The code around a place in a block that belongs to another method, or null.
	/// </summary>
	/// <param name="block">The block.</param>
	/// <param name="place">The place.</param>
	/// <param name="find">Looks for it.</param>
	public InlinedCode? GetCode(LiftedBlock block, HiddenMember place, Func<InlinedCode?> find)
	{
		if (!codes.TryGetValue((block, place), out InlinedCode? code))
		{
			code = find();
			codes.Add((block, place), code);
		}
		return code;
	}

	/// <summary>
	/// The code with branches around a place that belongs to another method, or null.
	/// </summary>
	/// <remarks>
	/// Most places have none, and it takes long to find that out. It is still true after a change of blocks that nobody has looked at.
	/// </remarks>
	/// <param name="method">The method.</param>
	/// <param name="place">The place.</param>
	/// <param name="find">Looks for it and notes the blocks that it needs.</param>
	public InlinedRegion? GetRegion(LiftedMethod method, HiddenMember place, Func<BlockReads, InlinedRegion?> find)
	{
		if (withoutRegions.TryGetValue(place, out BlockReads? known) && known.AreSame(method))
		{
			return null;
		}
		BlockReads reads = new(method);
		InlinedRegion? region = find(reads);
		if (region is null)
		{
			withoutRegions[place] = reads;
		}
		return region;
	}

	/// <summary>
	/// A method with all of its calls put back.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="restore">Puts them back.</param>
	public LiftedMethod GetRestored(LiftedMethod method, Func<LiftedMethod> restore)
	{
		if (!restored.TryGetValue(method, out LiftedMethod? result))
		{
			result = restore();
			restored.Add(method, result);
		}
		return result;
	}
}
