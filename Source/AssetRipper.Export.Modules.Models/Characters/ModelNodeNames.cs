using SharpGLTF.Schema2;

namespace AssetRipper.Export.Modules.Models.Characters;

/// <summary>
/// Gives every node a name of its own while a model is built, and the real names back at the end.
/// </summary>
/// <remarks>
/// SharpGLTF refuses a skin when any two nodes below the same root share a name, whether they are bones or not. Characters
/// repeat names all the time, for example in a second skeleton for physics. glTF itself has nothing against it.
/// </remarks>
internal sealed class ModelNodeNames
{
	private readonly Dictionary<string, string> realNames = new(StringComparer.Ordinal);

	/// <summary>
	/// Makes a working name. Every node and every mesh instance of a model gets its name from here.
	/// </summary>
	public string Add(string realName)
	{
		string workingName = $"{realNames.Count}:{realName}";
		realNames.Add(workingName, realName);
		return workingName;
	}

	/// <summary>
	/// Replaces the working names in a finished model with the real ones.
	/// </summary>
	public void Restore(ModelRoot model)
	{
		foreach (Node node in model.LogicalNodes)
		{
			if (node.Name is not null && realNames.TryGetValue(node.Name, out string? realName))
			{
				node.Name = realName;
			}
		}
	}
}
