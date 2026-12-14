using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Processing.Prefabs;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_8;
using AssetRipper.SourceGenerated.Extensions;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Text.Json;
using IComponent = AssetRipper.SourceGenerated.Classes.ClassID_2.IComponent;
using Math = System.Math;

namespace AssetRipper.GUI.Web.MCP.Tools;

/// <summary>
/// The tools that show scenes and GameObjects: <c>scene_hierarchy</c> and <c>gameobject_components</c>.
/// </summary>
/// <remarks>
/// They answer from the loaded game, so a scene's structure or a prefab's components are available without exporting
/// and parsing the scene YAML.
/// </remarks>
[McpServerToolType]
internal sealed class SceneTools
{
	/// <summary>
	/// Fields every component has, which <c>gameobject_components</c> leaves out of the field values.
	/// </summary>
	private static readonly HashSet<string> CommonComponentFields = new(StringComparer.Ordinal)
	{
		"m_ObjectHideFlags",
		"m_CorrespondingSourceObject",
		"m_PrefabInstance",
		"m_PrefabAsset",
		"m_PrefabParentObject",
		"m_PrefabInternal",
		"m_GameObject",
		"m_Enabled",
		"m_EditorHideFlags",
		"m_Script",
		"m_Name",
		"m_EditorClassIdentifier",
	};

	[McpServerTool(Name = "scene_hierarchy", ReadOnly = true, OpenWorld = false)]
	[Description("No args: list scenes. With scene or root id: the GameObject tree as flat nodes {i,p=parent,d=depth,id,name,comps,children}, bounded and filterable.")]
	public static CallToolResult SceneHierarchy(
		[Description("Scene id (s:..), name or path.")] string? scene = null,
		[Description("A GameObject or prefab id whose subtree to show, instead of a scene.")] string? root = null,
		[Description("Deepest level, 0-16; default 3, or 16 with a filter.")] int? maxDepth = null,
		[Description("Nodes per page, 1-2000.")] int maxNodes = 200,
		[Description("Keep GameObjects whose name contains this, with their ancestors.")] string? nameContains = null,
		[Description("Keep GameObjects with a component whose class or script name contains this, with their ancestors.")] string? component = null,
		[Description("List component names per node.")] bool includeComponents = true,
		[Description("Node index to start at.")] int offset = 0,
		int maxBytes = McpResponse.DefaultMaxBytes)
	{
		return McpResults.Run("scene_hierarchy", () =>
		{
			McpGameCache cache = McpGame.Require();
			McpResponse response = new(maxBytes);
			if (string.IsNullOrEmpty(scene) && string.IsNullOrEmpty(root))
			{
				WriteSceneList(response, cache);
				return response.ToResult();
			}

			List<IGameObject> roots;
			Utf8JsonWriter json = response.Json;
			json.WriteStartObject();
			if (!string.IsNullOrEmpty(root))
			{
				IGameObject gameObject = ResolveGameObject(cache.ResolveAsset(root));
				roots = [gameObject];
				json.WriteStartObject("root");
				json.WriteString("id", cache.AssetId(gameObject));
				json.WriteString("name", gameObject.Name.String);
				json.WriteEndObject();
			}
			else
			{
				SceneDefinition sceneDefinition = cache.TryResolveScene(scene!) ?? throw new McpToolException(McpErrorCode.NotFound, $"No scene matches '{scene}'.", "Call scene_hierarchy without arguments to list scenes.");
				roots = GetRoots(cache, sceneDefinition);
				json.WriteStartObject("scene");
				json.WriteString("id", cache.SceneId(sceneDefinition));
				json.WriteString("name", sceneDefinition.Name);
				json.WriteString("path", sceneDefinition.Path);
				json.WriteEndObject();
			}

			bool filtered = !string.IsNullOrEmpty(nameContains) || !string.IsNullOrEmpty(component);
			int depthLimit = Math.Clamp(maxDepth ?? (filtered ? 16 : 3), 0, 16);
			List<Node> nodes = BuildTree(roots, depthLimit);
			if (filtered)
			{
				nodes = Filter(nodes, n => McpText.ContainsIgnoreCase(n.GameObject.Name.String, nameContains)
					&& (string.IsNullOrEmpty(component) || GetComponentNames(n.GameObject, true).Any(c => c.Contains(component, StringComparison.OrdinalIgnoreCase))));
			}

			int start = Math.Max(0, offset);
			int pageSize = Math.Clamp(maxNodes, 1, 2000);
			json.WriteNumber("totalNodes", nodes.Count);
			json.WriteNumber("maxDepth", depthLimit);
			json.WriteStartArray("nodes");
			int returned = 0;
			for (int i = start; i < nodes.Count && returned < pageSize; i++)
			{
				Node node = nodes[i];
				byte[] item = McpResponse.Build(w =>
				{
					w.WriteStartObject();
					w.WriteNumber("i", i);
					w.WriteNumber("p", node.Parent);
					w.WriteNumber("d", node.Depth);
					w.WriteString("id", cache.AssetId(node.GameObject));
					w.WriteString("name", McpText.Truncate(node.GameObject.Name.String, 200));
					if (!node.GameObject.GetIsActive())
					{
						w.WriteBoolean("active", false);
					}
					if (includeComponents)
					{
						w.WriteStartArray("comps");
						foreach (string name in GetComponentNames(node.GameObject, false))
						{
							w.WriteStringValue(name);
						}
						w.WriteEndArray();
					}
					w.WriteNumber("children", node.ChildCount);
					w.WriteEndObject();
				});
				if (!response.Fits(item.Length + 100))
				{
					break;
				}
				response.WriteRaw(item);
				returned++;
			}
			json.WriteEndArray();
			json.WriteNumber("offset", start);
			json.WriteNumber("returned", returned);
			json.WriteBoolean("truncated", start + returned < nodes.Count);
			if (start + returned < nodes.Count)
			{
				json.WriteNumber("nextOffset", start + returned);
			}
			json.WriteEndObject();
			return response.ToResult();
		});
	}

	[McpServerTool(Name = "gameobject_components", ReadOnly = true, OpenWorld = false)]
	[Description("A GameObject's path, state and components with script names, script GUID/fileID and optionally bounded field values. Accepts a component or prefab id too.")]
	public static CallToolResult GameObjectComponents(
		[Description("GameObject, component or prefab id.")] string id,
		[Description("Include each component's field values.")] bool includeFields = false,
		[Description("Bytes of field values per component, 256-8192.")] int fieldsMaxBytes = 1024,
		[Description("List child ids and names.")] bool includeChildren = false,
		int maxBytes = McpResponse.DefaultMaxBytes)
	{
		return McpResults.Run("gameobject_components", () =>
		{
			McpGameCache cache = McpGame.Require();
			IGameObject gameObject = ResolveGameObject(cache.ResolveAsset(id));
			int fieldBudget = Math.Clamp(fieldsMaxBytes, 256, 8192);
			McpResponse response = new(maxBytes);
			Utf8JsonWriter json = response.Json;
			json.WriteStartObject();
			json.WriteStartObject("gameObject");
			json.WriteString("id", cache.AssetId(gameObject));
			json.WriteString("name", gameObject.Name.String);
			json.WriteBoolean("active", gameObject.GetIsActive());
			json.WriteNumber("layer", gameObject.Layer);
			string tag = gameObject.TagString.String;
			if (!string.IsNullOrEmpty(tag) && tag != "Untagged")
			{
				json.WriteString("tag", tag);
			}
			if (gameObject.TryGetComponent(out ITransform? transform))
			{
				json.WriteString("path", transform.GetRootPath());
			}
			if (gameObject.Collection.Scene is { } scene)
			{
				json.WriteString("scene", cache.SceneId(scene));
				json.WriteString("sceneName", scene.Name);
			}
			if (gameObject.MainAsset is PrefabHierarchyObject prefab)
			{
				json.WriteString("prefab", cache.AssetId(prefab));
				json.WriteString("prefabName", prefab.Name.String);
			}
			json.WriteEndObject();

			ScriptGuidResolver? resolver = null;
			bool truncated = false;
			int total = 0;
			int returned = 0;
			json.WriteStartArray("components");
			foreach (IComponent? componentAsset in gameObject.GetComponentAccessList())
			{
				total++;
				if (componentAsset is null)
				{
					continue;
				}
				byte[] item = McpResponse.Build(w =>
				{
					w.WriteStartObject();
					w.WriteString("id", cache.AssetId(componentAsset));
					w.WriteString("class", componentAsset.ClassName);
					if (componentAsset is IBehaviour behaviour)
					{
						w.WriteBoolean("enabled", behaviour.Enabled_C8 != 0);
					}
					if (componentAsset is IMonoBehaviour monoBehaviour)
					{
						w.WriteBoolean("structure", monoBehaviour.Structure is not null);
						if (monoBehaviour.ScriptP is IMonoScript script)
						{
							resolver ??= cache.GetScriptResolver(McpGame.Settings);
							ScriptGuidResolver.ScriptMapping mapping = resolver.Resolve(script);
							w.WriteStartObject("script");
							w.WriteString("id", cache.AssetId(script));
							w.WriteString("name", script.GetFullName());
							w.WriteString("assembly", script.GetAssemblyNameFixed());
							w.WriteString("guid", mapping.Guid);
							w.WriteNumber("fileId", mapping.FileId);
							w.WriteEndObject();
						}
						else
						{
							w.WriteNull("script");
						}
					}
					if (includeFields)
					{
						BoundedAssetJsonWalker walker = new(null, 4, 10, fieldBudget, excludedRootFields: CommonComponentFields, resolveReference: AssetTools.CreateResolver(cache, componentAsset));
						if (walker.Write(componentAsset) is { } fields)
						{
							w.WritePropertyName("fields");
							w.WriteRawValue(fields, skipInputValidation: true);
							truncated |= walker.Truncated;
						}
					}
					w.WriteEndObject();
				});
				if (!response.Fits(item.Length + 200))
				{
					truncated = true;
					continue;
				}
				response.WriteRaw(item);
				returned++;
			}
			json.WriteEndArray();
			json.WriteNumber("componentCount", total);

			List<IGameObject> children = gameObject.GetChildren().ToList();
			json.WriteNumber("childCount", children.Count);
			if (includeChildren && children.Count > 0)
			{
				json.WriteStartArray("children");
				int listed = 0;
				foreach (IGameObject child in children)
				{
					if (listed >= 100 || !response.Fits(120))
					{
						truncated = true;
						break;
					}
					json.WriteStartObject();
					json.WriteString("id", cache.AssetId(child));
					json.WriteString("name", McpText.Truncate(child.Name.String, 120));
					json.WriteEndObject();
					listed++;
				}
				json.WriteEndArray();
			}
			json.WriteBoolean("truncated", truncated || returned < total);
			json.WriteEndObject();
			return response.ToResult();
		});
	}

	/// <summary>
	/// The GameObject an id refers to: the GameObject itself, a component's owner, or a prefab's root.
	/// </summary>
	internal static IGameObject ResolveGameObject(IUnityObjectBase asset)
	{
		return asset switch
		{
			IGameObject gameObject => gameObject,
			IComponent { GameObject_C2P: { } owner } => owner,
			PrefabHierarchyObject prefab => prefab.Root,
			_ => throw McpToolException.Invalid($"The asset is a {asset.ClassName}, not a GameObject, component or prefab."),
		};
	}

	/// <summary>
	/// The root GameObjects of a scene.
	/// </summary>
	internal static List<IGameObject> GetRoots(McpGameCache cache, SceneDefinition scene)
	{
		if (cache.Stats.SceneHierarchies.TryGetValue(scene, out SceneHierarchyObject? hierarchy))
		{
			return hierarchy.GetRoots().ToList();
		}
		return scene.Assets.OfType<IGameObject>().Where(GameObjectExtensions.IsRoot).ToList();
	}

	/// <summary>
	/// The short names of a GameObject's components: the script class name for MonoBehaviours.
	/// </summary>
	/// <param name="gameObject">The GameObject.</param>
	/// <param name="includeTransform">False to leave out Transform, which every GameObject has.</param>
	internal static IEnumerable<string> GetComponentNames(IGameObject gameObject, bool includeTransform)
	{
		foreach (IComponent? component in gameObject.GetComponentAccessList())
		{
			if (component is null)
			{
				yield return "<missing>";
			}
			else if (component is IMonoBehaviour monoBehaviour)
			{
				yield return monoBehaviour.ScriptP is IMonoScript script ? script.ClassName_R.String : "MonoBehaviour";
			}
			else if (includeTransform || component.ClassName != "Transform")
			{
				yield return component.ClassName;
			}
		}
	}

	private static void WriteSceneList(McpResponse response, McpGameCache cache)
	{
		Utf8JsonWriter json = response.Json;
		McpGameStats stats = cache.Stats;
		json.WriteStartObject();
		json.WriteNumber("total", stats.Scenes.Count);
		json.WriteStartArray("scenes");
		int returned = 0;
		foreach (SceneDefinition scene in stats.Scenes)
		{
			byte[] item = McpResponse.Build(w =>
			{
				List<IGameObject> roots = GetRoots(cache, scene);
				w.WriteStartObject();
				w.WriteString("id", cache.SceneId(scene));
				w.WriteString("name", scene.Name);
				w.WriteString("path", scene.Path);
				w.WriteString("guid", scene.GUID.ToString());
				w.WriteNumber("collections", scene.Collections.Count);
				w.WriteNumber("roots", roots.Count);
				w.WriteNumber("gameObjects", scene.Assets.OfType<IGameObject>().Count());
				w.WriteEndObject();
			});
			if (!response.Fits(item.Length + 100))
			{
				break;
			}
			response.WriteRaw(item);
			returned++;
		}
		json.WriteEndArray();
		json.WriteNumber("returned", returned);
		json.WriteNumber("prefabs", stats.Prefabs.Count);
		json.WriteEndObject();
	}

	private static List<Node> BuildTree(List<IGameObject> roots, int maxDepth)
	{
		List<Node> nodes = [];
		HashSet<IGameObject> visited = new(ReferenceEqualityComparer.Instance);
		foreach (IGameObject root in roots)
		{
			Add(root, -1, 0);
		}
		return nodes;

		void Add(IGameObject gameObject, int parent, int depth)
		{
			if (!visited.Add(gameObject))
			{
				return;
			}
			List<IGameObject> children = gameObject.GetChildren().ToList();
			int index = nodes.Count;
			nodes.Add(new Node(gameObject, parent, depth, children.Count));
			if (depth < maxDepth)
			{
				foreach (IGameObject child in children)
				{
					Add(child, index, depth + 1);
				}
			}
		}
	}

	private static List<Node> Filter(List<Node> nodes, Func<Node, bool> matches)
	{
		bool[] keep = new bool[nodes.Count];
		for (int i = nodes.Count - 1; i >= 0; i--)
		{
			if (keep[i] || matches(nodes[i]))
			{
				keep[i] = true;
				if (nodes[i].Parent >= 0)
				{
					keep[nodes[i].Parent] = true;
				}
			}
		}
		// Parents come before their children, so the kept nodes can be renumbered in one pass.
		int[] newIndex = new int[nodes.Count];
		List<Node> result = [];
		for (int i = 0; i < nodes.Count; i++)
		{
			if (keep[i])
			{
				newIndex[i] = result.Count;
				Node node = nodes[i];
				result.Add(node with { Parent = node.Parent >= 0 ? newIndex[node.Parent] : -1 });
			}
		}
		return result;
	}

	private readonly record struct Node(IGameObject GameObject, int Parent, int Depth, int ChildCount);
}
