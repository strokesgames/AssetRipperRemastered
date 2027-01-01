using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Processing;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;
using System.Runtime.CompilerServices;

namespace AssetRipper.GUI.Web.SceneViewer;

/// <summary>
/// What the scene viewer keeps about one loaded game: the scenes that were opened last, and the code of its scripts.
/// </summary>
/// <remarks>
/// It is only reachable through the game, so it goes away together with the game.
/// </remarks>
internal sealed class ViewerGame
{
	/// <summary>
	/// A description has up to 7 MB, and a scene is built again in under a second.
	/// </summary>
	internal const int MaxScenes = 8;

	private static readonly ConditionalWeakTable<GameBundle, ViewerGame> Games = new();

	private readonly Lock gate = new();
	/// <summary>
	/// The scenes that are ready or being built, the one that was used last at the end.
	/// </summary>
	private readonly List<SceneBuild> builds = [];

	private ViewerGame(GameData gameData)
	{
		Bundle = gameData.GameBundle;
		AssemblyManager = gameData.AssemblyManager;
		ScriptSource = new ScriptSource(gameData.AssemblyManager);
	}

	/// <summary>
	/// All files of the game.
	/// </summary>
	public GameBundle Bundle { get; }

	/// <summary>
	/// The assemblies of the game.
	/// </summary>
	public IAssemblyManager AssemblyManager { get; }

	/// <summary>
	/// The code of the scripts.
	/// </summary>
	public ScriptSource ScriptSource { get; }

	/// <summary>
	/// Gets the one instance for a game.
	/// </summary>
	public static ViewerGame Get(GameData gameData)
	{
		return Games.GetValue(gameData.GameBundle, _ => new ViewerGame(gameData));
	}

	/// <summary>
	/// Gets a scene of the game, and builds it when it is not there.
	/// </summary>
	public Task<ViewerScene> GetSceneAsync(SceneDefinition scene)
	{
		return GetSceneAsync(scene, () => ViewerSceneBuilder.Build(scene.Name, false, GetRoots(scene), scene.Assets));
	}

	/// <summary>
	/// Gets a prefab, and builds it when it is not there.
	/// </summary>
	/// <param name="root">The object at the top, see <see cref="FindRoot"/>.</param>
	public Task<ViewerScene> GetPrefabAsync(IGameObject root)
	{
		return GetSceneAsync(root, () => ViewerSceneBuilder.Build(root.Name, true, GetTransforms([root]), []));
	}

	/// <summary>
	/// Gets the scene for a key. Everybody who asks for the same key gets the same one, also while it is being built.
	/// </summary>
	/// <remarks>
	/// The build cannot be cancelled, otherwise somebody who closes a tab would break it for everybody else.
	/// A build that throws is taken out again, so the next request makes a new one.
	/// </remarks>
	internal Task<ViewerScene> GetSceneAsync(object key, Func<ViewerScene> build)
	{
		lock (gate)
		{
			int index = builds.FindIndex(existing => ReferenceEquals(existing.Key, key));
			if (index >= 0)
			{
				return Use(index).Task;
			}

			if (builds.Count >= MaxScenes)
			{
				builds.RemoveAt(0);
			}
			SceneBuild added = new(key);
			builds.Add(added);
			added.Task = Task.Run(() =>
			{
				try
				{
					return build();
				}
				catch
				{
					lock (gate)
					{
						builds.Remove(added);
					}
					throw;
				}
			});
			return added.Task;
		}
	}

	/// <summary>
	/// Finds the scene that a browser already has.
	/// </summary>
	/// <param name="token">The <see cref="ViewerScene.Token"/>.</param>
	/// <returns>The scene, or null when it is not kept anymore.</returns>
	public ViewerScene? FindScene(string token)
	{
		lock (gate)
		{
			int index = builds.FindIndex(existing => existing.Task.IsCompletedSuccessfully && existing.Task.Result.Token.Equals(token, StringComparison.Ordinal));
			return index < 0 ? null : Use(index).Task.Result;
		}
	}

	/// <summary>
	/// Finds the object at the top. Damaged objects can be parents of each other, so no object is visited twice.
	/// </summary>
	public static IGameObject FindRoot(IGameObject gameObject)
	{
		HashSet<IGameObject> visited = new(ReferenceEqualityComparer.Instance);
		IGameObject root = gameObject;
		while (visited.Add(root) && root.TryGetComponent<ITransform>()?.Father_C4P?.GameObject_C4P is { } parent)
		{
			root = parent;
		}
		return root;
	}

	private SceneBuild Use(int index)
	{
		SceneBuild used = builds[index];
		builds.RemoveAt(index);
		builds.Add(used);
		return used;
	}

	/// <remarks>
	/// Released games do not store the order of the objects at the top, so for them it is the order in the file.
	/// </remarks>
	private static IEnumerable<ITransform> GetRoots(SceneDefinition scene)
	{
		return GetTransforms(scene.Assets.OfType<IGameObject>().Where(GameObjectExtensions.IsRoot)).OrderBy(transform => transform.RootOrder_C4);
	}

	private static IEnumerable<ITransform> GetTransforms(IEnumerable<IGameObject> gameObjects)
	{
		return gameObjects.Select(gameObject => gameObject.TryGetComponent<ITransform>()).WhereNotNull();
	}

	private sealed class SceneBuild(object key)
	{
		/// <summary>
		/// The scene or the object at the top.
		/// </summary>
		public object Key { get; } = key;

		/// <summary>
		/// The result. It is set before anybody else can see this.
		/// </summary>
		public Task<ViewerScene> Task { get; set; } = null!;
	}
}
