using AssetRipper.Assets.Collections;
using AssetRipper.GUI.Web.MCP;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_28;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;
using System.Text.Json;

namespace AssetRipper.GUI.Web.Tests.Mcp;

internal class BoundedAssetJsonWalkerTests
{
	[Test]
	public async Task LongListsEndWithAMoreMarker()
	{
		IGameObject gameObject = CreateGameObjectWithComponents(30);
		BoundedAssetJsonWalker walker = new(maxArrayItems: 20, maxBytes: 32768);
		JsonElement json = Parse(walker.Write(gameObject));
		JsonElement components = json.GetProperty("m_Components");

		using (Assert.Multiple())
		{
			await Assert.That(components.GetArrayLength()).IsEqualTo(21);
			await Assert.That(components[20].GetProperty("$more").GetInt32()).IsEqualTo(10);
			await Assert.That(walker.OmittedItems).IsEqualTo(10);
			await Assert.That(walker.Truncated).IsTrue();
		}
	}

	[Test]
	public async Task FieldPathSelectsOneListItem()
	{
		IGameObject gameObject = CreateGameObjectWithComponents(5);
		long expectedPathId = gameObject.GetComponentAccessList().ElementAt(3)!.PathID;
		BoundedAssetJsonWalker walker = new("m_Components[3].m_Component", resolveReference: (_, pathId) => $"a:{pathId}");
		JsonElement json = Parse(walker.Write(gameObject));

		using (Assert.Multiple())
		{
			await Assert.That(walker.Found).IsTrue();
			await Assert.That(json.GetProperty("pathID").GetInt64()).IsEqualTo(expectedPathId);
			await Assert.That(json.GetProperty("id").GetString()).IsEqualTo($"a:{expectedPathId}");
		}
	}

	[Test]
	public async Task MissingFieldReportsTheFieldsThatExist()
	{
		IGameObject gameObject = CreateGameObjectWithComponents(1);
		BoundedAssetJsonWalker walker = new("m_DoesNotExist");
		byte[]? json = walker.Write(gameObject);

		using (Assert.Multiple())
		{
			await Assert.That(json).IsNull();
			await Assert.That(walker.MissReason).Contains("m_DoesNotExist");
			await Assert.That(walker.RootFieldNames.Contains("m_Name")).IsTrue();
			await Assert.That(walker.RootFieldNames.Contains("m_Components")).IsTrue();
		}
	}

	[Test]
	public async Task OutOfRangeIndexIsAMiss()
	{
		IGameObject gameObject = CreateGameObjectWithComponents(2);
		BoundedAssetJsonWalker walker = new("m_Components[5]");

		using (Assert.Multiple())
		{
			await Assert.That(walker.Write(gameObject)).IsNull();
			await Assert.That(walker.MissReason).Contains("out of range");
		}
	}

	[Test]
	public async Task LongStringsAreCut()
	{
		IGameObject gameObject = CreateGameObjectWithComponents(0);
		gameObject.Name = new string('x', 2000);
		BoundedAssetJsonWalker walker = new("m_Name", maxStringChars: 100);
		string value = Parse(walker.Write(gameObject)).GetString()!;

		using (Assert.Multiple())
		{
			await Assert.That(value).StartsWith(new string('x', 100) + "…[+1900 chars]");
			await Assert.That(walker.CutStrings).IsEqualTo(1);
		}
	}

	[Test]
	public async Task ByteArraysAreSummarized()
	{
		ITexture2D texture = AssetCreator.CreateCollection(UnityVersion.V_2022).CreateTexture2D();
		texture.ImageData_C28 = Enumerable.Range(0, 5000).Select(i => (byte)(i % 256)).ToArray();
		BoundedAssetJsonWalker walker = new("m_ImageData");
		JsonElement json = Parse(walker.Write(texture));

		using (Assert.Multiple())
		{
			await Assert.That(json.GetProperty("$bytes").GetInt32()).IsEqualTo(5000);
			await Assert.That(json.GetProperty("head").GetString()).StartsWith("000102030405");
			await Assert.That(json.GetProperty("sha1").GetString()!.Length).IsEqualTo(40);
			await Assert.That(walker.SummarizedBytes).IsEqualTo(5000);
		}
	}

	[Test]
	public async Task DepthLimitReplacesDeepObjects()
	{
		IGameObject gameObject = CreateGameObjectWithComponents(2);
		BoundedAssetJsonWalker walker = new(maxDepth: 2);
		JsonElement json = Parse(walker.Write(gameObject));

		using (Assert.Multiple())
		{
			await Assert.That(json.GetProperty("m_Components")[0].GetString()).IsEqualTo("{…}");
			await Assert.That(walker.DepthCuts > 0).IsTrue();
		}
	}

	[Test]
	public async Task SmallBudgetStillGivesValidJson()
	{
		IGameObject gameObject = CreateGameObjectWithComponents(200);
		BoundedAssetJsonWalker walker = new(maxArrayItems: 1000, maxBytes: 300);
		byte[]? bytes = walker.Write(gameObject);
		JsonElement json = Parse(bytes);

		using (Assert.Multiple())
		{
			await Assert.That(bytes!.Length < 1000).IsTrue().Because("the walker stops adding content once the budget is reached");
			await Assert.That(json.ValueKind).IsEqualTo(JsonValueKind.Object);
			await Assert.That(walker.Truncated).IsTrue();
		}
	}

	[Test]
	public async Task NullReferencesAreWrittenAsNull()
	{
		IGameObject gameObject = CreateGameObjectWithComponents(0);
		ITransform transform = AssetCreator.CreateCollection(UnityVersion.V_2022).CreateTransform();
		BoundedAssetJsonWalker walker = new("m_Father");
		JsonElement json = Parse(walker.Write(transform));

		await Assert.That(json.ValueKind).IsEqualTo(JsonValueKind.Null);
	}

	[Test]
	public async Task PathSegmentsParseNamesAndIndices()
	{
		List<PathSegment> segments = PathSegment.Parse("m_SavedProperties.m_TexEnvs[2].Value");

		using (Assert.Multiple())
		{
			await Assert.That(segments.Count).IsEqualTo(4);
			await Assert.That(segments[2].IsIndex).IsTrue();
			await Assert.That(segments[2].Index).IsEqualTo(2);
			await Assert.That(PathSegment.Format(segments)).IsEqualTo("m_SavedProperties.m_TexEnvs[2].Value");
		}
	}

	[Test]
	public async Task MalformedPathIsRejected()
	{
		await Assert.That(() => PathSegment.Parse("m_Items[x]")).Throws<McpToolException>();
	}

	private static IGameObject CreateGameObjectWithComponents(int count)
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		IGameObject gameObject = collection.CreateGameObject();
		gameObject.Name = "Holder";
		for (int i = 0; i < count; i++)
		{
			ITransform transform = collection.CreateTransform();
			transform.GameObject_C4P = gameObject;
			gameObject.AddComponent(ClassIDType.Transform, transform);
		}
		return gameObject;
	}

	private static JsonElement Parse(byte[]? json)
	{
		return JsonDocument.Parse(json ?? throw new InvalidOperationException("The walker wrote nothing.")).RootElement.Clone();
	}
}
