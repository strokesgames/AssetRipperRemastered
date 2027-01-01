using AssetRipper.Export.Modules.Models.Viewing.Texts;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_25;
using System.Security.Cryptography;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// A scene or prefab that the browser shows, with the numbers that the browser uses for its objects, meshes and textures.
/// </summary>
/// <remarks>
/// It never changes after it was built, so requests can share it.
/// </remarks>
public sealed class ViewerScene
{
	/// <summary>
	/// The object numbers. Assets compare by reference.
	/// </summary>
	private readonly Dictionary<IGameObject, int> indices = new(ReferenceEqualityComparer.Instance);

	/// <summary>
	/// The name for people.
	/// </summary>
	public required string Name { get; init; }

	/// <summary>
	/// Belongs to this one build of the scene. Requests with numbers have it, so that they never mean another scene. See <see cref="CreateToken"/>.
	/// </summary>
	public required string Token { get; init; }

	/// <summary>
	/// The objects in the order of the walk, parents before children. Their place is their number.
	/// </summary>
	public required IReadOnlyList<IGameObject> Objects
	{
		get;
		init
		{
			field = value;
			for (int i = 0; i < value.Count; i++)
			{
				indices.TryAdd(value[i], i);
			}
		}
	}

	/// <summary>
	/// The number of the parent of each object, or -1.
	/// </summary>
	public required IReadOnlyList<int> Parents { get; init; }

	/// <summary>
	/// The meshes. Their place is their number.
	/// </summary>
	public required IReadOnlyList<GeometrySource> Meshes { get; init; }

	/// <summary>
	/// The textures, light maps included. Their place is their number.
	/// </summary>
	public required IReadOnlyList<ViewerTexture> Textures { get; init; }

	/// <summary>
	/// The numbers of the meshes in each chunk.
	/// </summary>
	public required IReadOnlyList<IReadOnlyList<int>> Chunks { get; init; }

	/// <summary>
	/// The whole answer of Scene.bin.
	/// </summary>
	public required byte[] Description { get; init; }

	/// <summary>
	/// The renderers that the browser can draw, whether the game shows them or not.
	/// </summary>
	public required IReadOnlySet<IRenderer> Drawable { get; init; }

	/// <summary>
	/// Renderers with a more detailed one at the same place. They are not shown, also when their object is on.
	/// </summary>
	public required IReadOnlySet<IRenderer> LowerDetails { get; init; }

	/// <summary>
	/// The texts in the order of their objects, also the ones that are off or not in the picture. An object can have more than one.
	/// </summary>
	public IReadOnlyList<ViewerText> Texts { get; init; } = [];

	/// <summary>
	/// Finds the number of an object.
	/// </summary>
	/// <returns>The number, or -1 when the object is not in this scene.</returns>
	public int IndexOf(IGameObject? gameObject)
	{
		return gameObject is not null && indices.TryGetValue(gameObject, out int index) ? index : -1;
	}

	/// <summary>
	/// Finds the object at the top of an object.
	/// </summary>
	/// <param name="index">The number of the object.</param>
	/// <returns>The number of the object at the top, which is the same one when it has no parent.</returns>
	public int GetRoot(int index)
	{
		while (Parents[index] >= 0)
		{
			index = Parents[index];
		}
		return index;
	}

	/// <summary>
	/// Makes a new random <see cref="Token"/>.
	/// </summary>
	public static string CreateToken()
	{
		return Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
	}
}
