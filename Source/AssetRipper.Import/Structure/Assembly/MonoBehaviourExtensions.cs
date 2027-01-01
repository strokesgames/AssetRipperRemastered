using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.SourceGenerated.Classes.ClassID_114;

namespace AssetRipper.Import.Structure.Assembly;

public static class MonoBehaviourExtensions
{
	public static SerializableStructure? LoadStructure(this IMonoBehaviour monoBehaviour)
	{
		// Another thread can load it at any moment, so this looks at it only once.
		return monoBehaviour.Structure switch
		{
			SerializableStructure structure => structure,
			UnloadedStructure unloadedStructure => unloadedStructure.LoadStructure(),
			_ => null,
		};
	}
}
