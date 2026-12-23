using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;

/// <summary>
/// The variables that somebody has claimed for the code of a method. A claim about a variable that does not exist or has another type
/// counts for nothing.
/// </summary>
internal sealed class KnownFrames : ICalleeFrames
{
	private readonly ImmutableArray<CalleeFrame> frames;
	private readonly ImmutableArray<FrameVariable> variables;
	private int next;

	/// <param name="frames">The claims, in the order in which the code of the methods begins.</param>
	/// <param name="variables">The variables of the caller.</param>
	public KnownFrames(ImmutableArray<CalleeFrame> frames, ImmutableArray<FrameVariable> variables)
	{
		this.frames = frames;
		this.variables = variables;
	}

	/// <inheritdoc/>
	public ImmutableArray<int>? Enter(LiftedMethod callee)
	{
		if (next >= frames.Length || frames[next].Method != callee.Method || frames[next].Variables.Length != callee.Variables.Length)
		{
			return null;
		}
		ImmutableArray<int> numbers = frames[next].Variables;
		for (int i = 0; i < numbers.Length; i++)
		{
			if (numbers[i] < 0 || numbers[i] >= variables.Length || variables[numbers[i]].Type != callee.Variables[i].Type)
			{
				return null;
			}
		}
		next++;
		return numbers;
	}
}
