using AssetRipper.Assets.Generics;
using AssetRipper.Import.Skipping;
using AssetRipper.SourceGenerated.Classes.ClassID_91;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.BlendTreeNodeConstant;
using AssetRipper.SourceGenerated.Subclasses.StateConstant;
using AssetRipper.SourceGenerated.Subclasses.StateMachineConstant;

namespace AssetRipper.Processing.AnimatorControllers;

/// <summary>
/// Removes cycles from the blend trees of a damaged animator controller.
/// </summary>
/// <remarks>
/// The nodes of a blend tree name their children by index. A blend tree that contains itself would be created again and again until the
/// stack is full, and no exception handling can contain that.
/// </remarks>
internal static class BlendTreeCycles
{
	private static SkipStep Cycle { get; } = new("has a blend tree that contains itself", "The motion at this place is missing.");

	/// <summary>
	/// Disconnects every blend tree from the blend trees that contain it.
	/// </summary>
	public static void Remove(IAnimatorController controller)
	{
		bool any = false;
		foreach (IStateMachineConstant stateMachine in controller.Controller.StateMachineArray.Select(pointer => pointer.Data))
		{
			foreach (IStateConstant state in stateMachine.StateConstantArray.Select(pointer => pointer.Data))
			{
				if (state.BlendTreeConstantArray.Count > 0)
				{
					any |= Remove(state.GetBlendTree().NodeArray.Select(pointer => pointer.Data).ToArray());
				}
			}
		}
		if (any)
		{
			SkipReport.ForLoading(controller).Add(new SkippedItem(SkippedName.Of(controller), SkippedName.OfFile(controller), Cycle, null));
		}
	}

	/// <summary>
	/// Follows the children of the first node, which is the root.
	/// </summary>
	/// <returns>True if there was a cycle.</returns>
	private static bool Remove(IBlendTreeNodeConstant[] nodes)
	{
		if (nodes.Length == 0)
		{
			return false;
		}
		bool any = false;
		bool[] visited = new bool[nodes.Length];
		bool[] isAncestor = new bool[nodes.Length];
		Stack<(int Node, int NextChild)> path = [];
		path.Push((0, 0));
		while (path.TryPop(out (int Node, int NextChild) current))
		{
			visited[current.Node] = true;
			AssetList<uint> children = nodes[current.Node].ChildIndices;
			if (current.NextChild >= children.Count)
			{
				isAncestor[current.Node] = false;
				continue;
			}
			isAncestor[current.Node] = true;
			path.Push((current.Node, current.NextChild + 1));
			uint child = children[current.NextChild];
			if (child >= nodes.Length || child == current.Node)
			{
				// A node that names itself as its child has no motion there, also in intact files.
				continue;
			}
			if (isAncestor[child])
			{
				children[current.NextChild] = (uint)current.Node;
				any = true;
			}
			else if (!visited[child])
			{
				path.Push(((int)child, 0));
			}
		}
		return any;
	}
}
