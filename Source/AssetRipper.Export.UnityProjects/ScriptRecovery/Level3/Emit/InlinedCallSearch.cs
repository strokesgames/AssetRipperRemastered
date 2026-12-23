using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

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
	private readonly Dictionary<(LiftedBlock Block, int Effect), ImmutableArray<Term>> values = [];
	private readonly Dictionary<(CalleeMeaning Callee, int Block, int Effect), BlockReads> withoutCallee = [];
	private readonly Dictionary<(LiftedBlock Block, int Effect), EffectRecorder> states = [];
	private LiftedMethod? current;
	private readonly Dictionary<CalleeMeaning, (CalleeMeaning Callee, ImmutableArray<CalleeFrame> Frames)?> expanded = [];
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
	/// Whether the code of a method does not begin at a position, no matter which place in it somebody asks about. Several hidden members
	/// of one type often lead to the same methods.
	/// </summary>
	/// <param name="method">The method to look in.</param>
	/// <param name="callee">The method to look for.</param>
	/// <param name="block">The number of the block.</param>
	/// <param name="effect">The number of the effect at which the code would begin.</param>
	/// <param name="reads">Gets the blocks on which the answer depends.</param>
	public bool IsWithoutCallee(LiftedMethod method, CalleeMeaning callee, int block, int effect, BlockReads reads)
	{
		if (method != current || !withoutCallee.TryGetValue((callee, block, effect), out BlockReads? known))
		{
			return false;
		}
		reads.Add(known);
		return true;
	}

	/// <summary>
	/// Notes that the code of a method does not begin at a position.
	/// </summary>
	public void AddWithoutCallee(LiftedMethod method, CalleeMeaning callee, int block, int effect, BlockReads reads)
	{
		if (method != current)
		{
			withoutCallee.Clear();
			current = method;
		}
		withoutCallee[(callee, block, effect)] = reads;
	}

	/// <summary>
	/// The state of a block before an effect. Whoever wants to go on from there needs a clone, because others get the same object.
	/// </summary>
	/// <param name="terms">The factory of the method.</param>
	/// <param name="block">The block.</param>
	/// <param name="effect">The number of the effect.</param>
	public EffectRecorder GetState(TermFactory terms, LiftedBlock block, int effect)
	{
		if (!states.TryGetValue((block, effect), out EffectRecorder? state))
		{
			state = EffectRecorder.Start(terms, block);
			foreach (Effect done in block.Effects.Take(effect))
			{
				EffectRepetition.Repeat(state, done, done.Arguments);
			}
			states.Add((block, effect), state);
		}
		return state;
	}

	/// <summary>
	/// Everything that a block computes from an effect on. Each method that could be the right one is compared with it.
	/// </summary>
	/// <param name="block">The block.</param>
	/// <param name="effect">The number of the effect.</param>
	/// <param name="find">Finds the values.</param>
	public ImmutableArray<Term> GetValues(LiftedBlock block, int effect, Func<IEnumerable<Term>> find)
	{
		if (!values.TryGetValue((block, effect), out ImmutableArray<Term> result))
		{
			result = [.. find()];
			values.Add((block, effect), result);
		}
		return result;
	}

	/// <summary>
	/// The meaning of a method with the code of all calls that the caller has nowhere. It is the same for every place in the caller.
	/// </summary>
	/// <param name="callee">The method.</param>
	/// <param name="expand">Puts the code of the calls into it.</param>
	public (CalleeMeaning Callee, ImmutableArray<CalleeFrame> Frames)? GetExpanded(CalleeMeaning callee, Func<(CalleeMeaning Callee, ImmutableArray<CalleeFrame> Frames)?> expand)
	{
		if (!expanded.TryGetValue(callee, out (CalleeMeaning, ImmutableArray<CalleeFrame>)? result))
		{
			result = expand();
			expanded.Add(callee, result);
		}
		return result;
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
