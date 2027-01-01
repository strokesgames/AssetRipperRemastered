using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Import.Skipping;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Primitives;
using AssetRipper.Processing;
using AssetRipper.Processing.Prefabs;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_1;
using AssetRipper.SourceGenerated.Classes.ClassID_2;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Classes.ClassID_65;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Tests.Skipping;

/// <summary>
/// Contradictory hierarchies are repaired before anything follows them.
/// </summary>
internal class HierarchyRepairTests
{
	private readonly ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);

	/// <summary>
	/// Without the repair, looking for the root of these objects never ends.
	/// </summary>
	[Test, Timeout(60_000)]
	public async Task CycleIsBrokenAtItsFirstTransform(CancellationToken cancellationToken)
	{
		ITransform first = CreateObject("First", null);
		ITransform second = CreateObject("Second", first);
		ITransform third = CreateObject("Third", second);
		first.Father_C4P = third;
		third.Children_C4P.Add(first);

		SkippedItem[] skipped = Process();

		using (Assert.Multiple())
		{
			await Assert.That(first.Father_C4P).IsNull();
			await Assert.That(third.Children_C4P).Count().IsEqualTo(0);
			await Assert.That(second.Father_C4P).IsEqualTo(first);
			await Assert.That(GetPrefabs()).IsEqualTo("First: First Second Third");
			await Assert.That(skipped).Count().IsEqualTo(1);
			await Assert.That(skipped[0].Name).IsEqualTo("Transform (path ID 2) of 'First'");
		}
	}

	[Test, Timeout(60_000)]
	public async Task TransformThatIsItsOwnParentIsDetached(CancellationToken cancellationToken)
	{
		ITransform transform = CreateObject("Object", null);
		transform.Father_C4P = transform;
		transform.Children_C4P.Add(transform);

		Process();

		using (Assert.Multiple())
		{
			await Assert.That(transform.Father_C4P).IsNull();
			await Assert.That(GetPrefabs()).IsEqualTo("Object: Object");
		}
	}

	/// <summary>
	/// Without the repair, both prefabs contain the child, and the export ends because an asset can only be in one file.
	/// </summary>
	[Test]
	public async Task ChildOfTwoParentsStaysWithTheOneThatItNames()
	{
		ITransform parent = CreateObject("Parent", null);
		ITransform child = CreateObject("Child", parent);
		ITransform other = CreateObject("Other", null);
		other.Children_C4P.Add(child);

		SkippedItem[] skipped = Process();

		using (Assert.Multiple())
		{
			await Assert.That(GetPrefabs()).IsEqualTo("Other: Other|Parent: Child Parent");
			await Assert.That(skipped).Count().IsEqualTo(1);
			await Assert.That(skipped[0].Name).Contains("Other");
		}
	}

	[Test]
	public async Task ChildWithoutAParentIsConnectedWithTheOneThatListsIt()
	{
		ITransform parent = CreateObject("Parent", null);
		ITransform child = CreateObject("Child", parent);
		child.Father_C4P = null;

		Process();

		using (Assert.Multiple())
		{
			await Assert.That(child.Father_C4P).IsEqualTo(parent);
			await Assert.That(GetPrefabs()).IsEqualTo("Parent: Child Parent");
		}
	}

	[Test]
	public async Task ChildThatItsParentDoesNotListIsAdded()
	{
		ITransform parent = CreateObject("Parent", null);
		ITransform child = CreateObject("Child", null);
		child.Father_C4P = parent;

		Process();

		await Assert.That(GetPrefabs()).IsEqualTo("Parent: Child Parent");
	}

	[Test]
	public async Task ComponentOfTwoObjectsStaysWithTheOneThatItNames()
	{
		ITransform first = CreateObject("First", null);
		ITransform second = CreateObject("Second", null);
		IBoxCollider collider = AddCollider(first.GameObject_C4P!);
		second.GameObject_C4P!.AddComponent(ClassIDType.BoxCollider, collider);

		SkippedItem[] skipped = Process();

		using (Assert.Multiple())
		{
			await Assert.That(first.GameObject_C4P!.TryGetComponent<IBoxCollider>()).IsEqualTo(collider);
			await Assert.That(second.GameObject_C4P!.TryGetComponent<IBoxCollider>()).IsNull();
			await Assert.That(skipped).Count().IsEqualTo(1);
		}
	}

	/// <summary>
	/// The transform names another object, which has its own transform. Without the repair, processing ends with an exception.
	/// </summary>
	[Test]
	public async Task TransformThatNamesAnotherObjectReturnsToItsOwn()
	{
		ITransform first = CreateObject("First", null);
		ITransform second = CreateObject("Second", null);
		IGameObject own = second.GameObject_C4P!;
		second.GameObject_C4P = first.GameObject_C4P;

		Process();

		using (Assert.Multiple())
		{
			await Assert.That(second.GameObject_C4P).IsEqualTo(own);
			await Assert.That(GetPrefabs()).IsEqualTo("First: First|Second: Second");
		}
	}

	/// <summary>
	/// The game object could not be read. Its child and its other components are kept with a new game object.
	/// </summary>
	[Test]
	public async Task MissingGameObjectIsReplaced()
	{
		ITransform parent = CreateObject("Parent", null);
		ITransform damaged = CreateObject("Damaged", parent);
		CreateObject("Child", damaged);
		IBoxCollider collider = AddCollider(damaged.GameObject_C4P!);
		SkipReport.TakeOut(damaged.GameObject_C4P!);

		SkippedItem[] skipped = Process();

		IGameObject replacement = damaged.GameObject_C4P!;
		using (Assert.Multiple())
		{
			await Assert.That(GetPrefabs()).IsEqualTo("Parent: Child Missing GameObject 3 Parent");
			await Assert.That(replacement.GetTransform()).IsEqualTo(damaged);
			await Assert.That(replacement.TryGetComponent<IBoxCollider>()).IsEqualTo(collider);
			await Assert.That(replacement.GetIsActive()).IsTrue();
			await Assert.That(skipped).Count().IsEqualTo(1);
		}
	}

	/// <summary>
	/// The new game objects used to be in the collection that receives the prefabs, which cannot change while the game objects are enumerated.
	/// So the step ended early, and the prefabs after that place were exported as single assets.
	/// </summary>
	/// <param name="damaged">How many of the six prefabs have a game object that could not be read.</param>
	[Test]
	[Arguments(1)]
	[Arguments(2)]
	[Arguments(6)]
	public async Task PrefabsWithoutAReadableGameObjectAreStillPrefabs(int damaged)
	{
		for (int i = 0; i < 6; i++)
		{
			IGameObject gameObject = CreateObject($"Prefab {i}", null).GameObject_C4P!;
			if (i < damaged)
			{
				SkipReport.TakeOut(gameObject);
			}
		}

		SkippedItem[] skipped = Process();

		using (Assert.Multiple())
		{
			await Assert.That(collection.Bundle.FetchAssets().OfType<PrefabHierarchyObject>()).Count().IsEqualTo(6);
			await Assert.That(skipped).Count().IsEqualTo(damaged);
			await Assert.That(skipped.All(item => item.ToString().Contains("belongs to a game object that is missing", StringComparison.Ordinal))).IsTrue();
		}
	}

	/// <summary>
	/// Both transforms name the object, and the object lists both. Only the children of one of them are found from the object,
	/// so those of the other one used to be in no prefab, without a word.
	/// </summary>
	[Test]
	public async Task SecondTransformOfAnObjectGetsAnObjectOfItsOwn()
	{
		ITransform first = CreateObject("Object", null);
		CreateObject("Child", first);
		ITransform second = collection.CreateTransform();
		second.GameObject_C4P = first.GameObject_C4P;
		first.GameObject_C4P!.AddComponent(ClassIDType.Transform, second);
		CreateObject("Child of the second", second);

		SkippedItem[] skipped = Process();

		using (Assert.Multiple())
		{
			await Assert.That(first.GameObject_C4P!.Components).Count().IsEqualTo(1);
			await Assert.That(GetPrefabs()).IsEqualTo("Missing GameObject 0: Child of the second Missing GameObject 0|Object: Child Object");
			await Assert.That(skipped[0].ToString()).StartsWith("Transform (path ID 5) of 'Object'").And.Contains("belongs to an object that has another transform");
		}
	}

	/// <summary>
	/// Whatever contradicts each other, every object has a place in exactly one prefab afterwards, and nothing throws. An object with two
	/// transforms, whose hierarchies led to each other, used to end the program, because the stack was full.
	/// </summary>
	[Test, Timeout(120_000)]
	public async Task RandomlyDamagedHierarchiesHaveAPlaceForEveryObject(CancellationToken cancellationToken)
	{
		const int Count = 1000;
		List<string> failures = [];
		for (int seed = 0; seed < Count; seed++)
		{
			GameBundle gameBundle = CreateDamagedGame(new Random(seed));
			GameData gameData = new(gameBundle, UnityVersion.V_2022, new BaseManager(_ => { }), null);
			ContainedProcessor.Run(new HierarchyRepairProcessor(), gameData);
			ContainedProcessor.Run(new PrefabProcessor(), gameData);

			List<IGameObject> placed = gameBundle.FetchAssets().OfType<PrefabHierarchyObject>().SelectMany(prefab => prefab.GameObjects).ToList();
			bool complete = placed.Distinct().Count() == placed.Count
				&& gameBundle.FetchAssets().OfType<IGameObject>().All(placed.Contains)
				&& gameBundle.FetchAssets().OfType<ITransform>().All(transform => transform.GameObject_C4P is { } gameObject && placed.Contains(gameObject));
			SkippedItem? failed = SkipReport.ForLoading(gameBundle).GetItems().FirstOrDefault(item => item.Reason is not null && item.Step.Problem is "ended early" or "could not be put together");
			if (!complete || failed is not null)
			{
				failures.Add($"{seed} {failed}");
			}
		}

		await Assert.That(string.Join('|', failures.Take(10))).IsEqualTo("").Because($"{failures.Count} of {Count} cases fail");
	}

	/// <summary>
	/// Some games move objects out of sight like this. Only the square of the number is too large for a float.
	/// </summary>
	[Test]
	public async Task LargePositionAndScaleAreKept()
	{
		ITransform transform = CreateObject("Far away", null);
		transform.LocalPosition_C4.SetValues(2e19f, 5, float.MaxValue);
		transform.LocalScale_C4.SetValues(1, -3e20f, 1);

		SkippedItem[] skipped = Process();

		using (Assert.Multiple())
		{
			await Assert.That(transform.LocalPosition_C4.CastToStruct()).IsEqualTo(new Vector3(2e19f, 5, float.MaxValue));
			await Assert.That(transform.LocalScale_C4.CastToStruct()).IsEqualTo(new Vector3(1, -3e20f, 1));
			await Assert.That(skipped).IsEmpty();
		}
	}

	/// <summary>
	/// A GLB file cannot contain such values, so the whole scene used to be missing in the primary content export.
	/// </summary>
	[Test]
	public async Task ValuesThatAreNotANumberAreReset()
	{
		ITransform transform = CreateObject("Object", null);
		transform.LocalPosition_C4.SetValues(1, float.PositiveInfinity, 2);
		transform.LocalRotation_C4.SetValues(0, float.NaN, 0, 1);
		transform.LocalScale_C4.SetValues(2, 3, 4);

		SkippedItem[] skipped = Process();

		using (Assert.Multiple())
		{
			await Assert.That(transform.LocalPosition_C4.CastToStruct()).IsEqualTo(Vector3.Zero);
			await Assert.That(transform.LocalRotation_C4.CastToStruct()).IsEqualTo(Quaternion.Identity);
			await Assert.That(transform.LocalScale_C4.CastToStruct()).IsEqualTo(new Vector3(2, 3, 4));
			await Assert.That(skipped).Count().IsEqualTo(1);
		}
	}

	[Test]
	public async Task IntactHierarchyIsNotChanged()
	{
		ITransform parent = CreateObject("Parent", null);
		ITransform child = CreateObject("Child", parent);
		AddCollider(child.GameObject_C4P!);
		CreateObject("Grandchild", child);
		CreateObject("Other", null);

		SkippedItem[] skipped = Process();

		using (Assert.Multiple())
		{
			await Assert.That(skipped).IsEmpty();
			await Assert.That(GetPrefabs()).IsEqualTo("Other: Other|Parent: Child Grandchild Parent");
			await Assert.That(child.GameObject_C4P!.Components).Count().IsEqualTo(2);
		}
	}

	/// <summary>
	/// Creates eight objects in two files, and damages one to five of the references between them.
	/// </summary>
	private static GameBundle CreateDamagedGame(Random random)
	{
		GameBundle gameBundle = new();
		ProcessedAssetCollection[] files = [gameBundle.AddNewProcessedCollection("a", UnityVersion.V_2022), gameBundle.AddNewProcessedCollection("b", UnityVersion.V_2022)];
		List<ITransform> transforms = [];
		for (int i = 0; i < 8; i++)
		{
			ITransform? parent = i > 0 && random.Next(4) != 0 ? transforms[random.Next(i)] : null;
			transforms.Add(CreateObject(files[random.Next(2)], $"Object {i}", parent));
		}
		for (int i = random.Next(1, 6); i > 0; i--)
		{
			ITransform transform = transforms[random.Next(8)];
			ITransform other = transforms[random.Next(8)];
			switch (random.Next(7))
			{
				case 0:
					transform.Father_C4P = other;
					break;
				case 1:
					transform.Children_C4P.Add(other);
					break;
				case 2:
					transform.GameObject_C4P = other.GameObject_C4P;
					break;
				case 3:
					other.GameObject_C4P?.AddComponent(ClassIDType.Transform, transform);
					break;
				case 4:
					transform.Father_C4P = null;
					break;
				case 5:
					transform.GameObject_C4P = null;
					break;
				default:
					if (transform.GameObject_C4P is { } gameObject)
					{
						SkipReport.TakeOut(gameObject);
					}
					break;
			}
		}
		return gameBundle;
	}

	private SkippedItem[] Process()
	{
		GameBundle gameBundle = (GameBundle)collection.Bundle;
		GameData gameData = new(gameBundle, collection.Version, new BaseManager(_ => { }), null);
		new HierarchyRepairProcessor().Process(gameData);
		new PrefabProcessor().Process(gameData);
		return SkipReport.ForLoading(gameBundle).GetItems();
	}

	/// <summary>
	/// The prefabs, each with the names of its game objects.
	/// </summary>
	private string GetPrefabs()
	{
		return string.Join('|', collection.Bundle.FetchAssets().OfType<PrefabHierarchyObject>()
			.Select(prefab => $"{prefab.Name}: {string.Join(' ', prefab.GameObjects.Select(gameObject => gameObject.Name.String).Order(StringComparer.Ordinal))}")
			.Order(StringComparer.Ordinal));
	}

	private ITransform CreateObject(string name, ITransform? parent) => CreateObject(collection, name, parent);

	private static ITransform CreateObject(ProcessedAssetCollection collection, string name, ITransform? parent)
	{
		IGameObject gameObject = collection.CreateGameObject();
		gameObject.Name = name;
		ITransform transform = collection.CreateTransform();
		transform.GameObject_C4P = gameObject;
		gameObject.AddComponent(ClassIDType.Transform, transform);
		if (parent is not null)
		{
			transform.Father_C4P = parent;
			parent.Children_C4P.Add(transform);
		}
		return transform;
	}

	private IBoxCollider AddCollider(IGameObject gameObject)
	{
		IBoxCollider collider = collection.CreateBoxCollider();
		((IComponent)collider).GameObject_C2P = gameObject;
		gameObject.AddComponent(ClassIDType.BoxCollider, collider);
		return collider;
	}
}
