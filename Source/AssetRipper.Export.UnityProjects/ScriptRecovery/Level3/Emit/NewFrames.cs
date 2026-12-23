using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Makes new variables for every method whose code is put into another one, and remembers whose they are.
/// </summary>
internal sealed class NewFrames : ICalleeFrames
{
	private readonly ImmutableArray<FrameVariable>.Builder variables = ImmutableArray.CreateBuilder<FrameVariable>();
	private readonly ImmutableArray<CalleeFrame>.Builder frames = ImmutableArray.CreateBuilder<CalleeFrame>();

	/// <summary>
	/// All variables.
	/// </summary>
	public ImmutableArray<FrameVariable> Variables => variables.ToImmutable();

	/// <summary>
	/// The methods and the numbers of their variables.
	/// </summary>
	public ImmutableArray<CalleeFrame> Frames => frames.ToImmutable();

	/// <inheritdoc/>
	public ImmutableArray<int>? Enter(LiftedMethod callee)
	{
		ImmutableArray<int>.Builder numbers = ImmutableArray.CreateBuilder<int>(callee.Variables.Length);
		foreach (FrameVariable variable in callee.Variables)
		{
			numbers.Add(variables.Count);
			variables.Add(new FrameVariable(variables.Count, variable.Type));
		}
		CalleeFrame frame = new(callee.Method, numbers.MoveToImmutable());
		frames.Add(frame);
		return frame.Variables;
	}
}
