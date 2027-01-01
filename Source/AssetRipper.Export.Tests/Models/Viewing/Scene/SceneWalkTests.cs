using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.SourceGenerated;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Classes.ClassID_4;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Scene;

/// <summary>
/// The numbers, names and places that the browser gets for the objects of a scene.
/// </summary>
internal class SceneWalkTests
{
	[Test]
	public async Task ObjectsComeAfterTheirParentsInTheOrderOfTheGame()
	{
		ModelTestGame game = new();
		ITransform house = game.CreateObject("House");
		ITransform car = game.CreateObject("Car");
		ITransform kitchen = game.CreateObject("Kitchen", house);
		game.CreateObject("Bath", house);
		game.CreateObject("Table", kitchen);

		ViewerScene scene = ViewerSceneBuilder.Build("Level", false, [car, house], []);
		SceneDescription description = SceneDescription.Read(scene);

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(", ", description.Names)).IsEqualTo("Car, House, Kitchen, Table, Bath");
			await Assert.That(string.Join(", ", description.Parents)).IsEqualTo("-1, -1, 1, 2, 1");
			await Assert.That(scene.IndexOf(kitchen.GameObject_C4P)).IsEqualTo(2).Because("the server and the browser mean the same object with a number");
			await Assert.That(scene.Parents.SequenceEqual(description.Parents)).IsTrue();
			await Assert.That(description.Header.GetProperty("counts").GetProperty("objects").GetInt32()).IsEqualTo(5);
		}
	}

	[Test]
	public async Task AnObjectIsOffWhenAParentIsOff()
	{
		ModelTestGame game = new();
		ITransform house = game.CreateObject("House");
		ITransform room = game.CreateObject("Room", house);
		game.CreateObject("Table", room);
		game.CreateObject("Garden", house);
		room.GameObject_C4P!.SetIsActive(false);

		SceneDescription description = SceneDescription.Build(house);

		const ViewerObjectFlags On = ViewerObjectFlags.Active | ViewerObjectFlags.ActiveInHierarchy;
		await Assert.That(description.Flags.SequenceEqual([On, ViewerObjectFlags.None, ViewerObjectFlags.Active, On])).IsTrue().Because(string.Join(", ", description.Flags));
	}

	[Test]
	public async Task RenderersAndScriptsAreInTheFlagsAndClasses()
	{
		ModelTestGame game = new();
		ITransform shop = game.CreateObject("Shop");
		game.AddMesh(shop, game.CreateMesh("Shop"), game.CreateMaterial("Wall"));
		IMonoScript script = game.Collection.CreateMonoScript();
		script.ClassName_R = "HatShop";
		ModelTestGame.AddComponent(shop, ClassIDType.MonoBehaviour, game.Collection.CreateMonoBehaviour()).ScriptP = script;
		ModelTestGame.AddComponent(game.CreateObject("Broken", shop), ClassIDType.MonoBehaviour, game.Collection.CreateMonoBehaviour());

		SceneDescription description = SceneDescription.Build(shop);

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(", ", description.Classes[0])).IsEqualTo("Transform, MeshFilter, MeshRenderer, HatShop").Because("somebody searches for the name of a script, and not for MonoBehaviour");
			await Assert.That(string.Join(", ", description.Classes[1])).IsEqualTo("Transform, MonoBehaviour").Because("the script of this one does not exist");
			await Assert.That(description.Flags[0]).IsEqualTo(ViewerObjectFlags.Active | ViewerObjectFlags.ActiveInHierarchy | ViewerObjectFlags.Renderer | ViewerObjectFlags.Script);
		}
	}

	/// <summary>
	/// In a damaged file, two objects can name the same child, or a child can be missing.
	/// </summary>
	[Test]
	public async Task AnObjectComesOnlyOnceAndAMissingOneNotAtAll()
	{
		ModelTestGame game = new();
		ITransform first = game.CreateObject("First");
		ITransform second = game.CreateObject("Second");
		ITransform child = game.CreateObject("Child", first);
		second.Children_C4P.Add(child);
		first.Children_C4.AddNew();
		game.CreateObject("Last", first);

		SceneDescription description = SceneDescription.Build(first, second);

		await Assert.That(string.Join(", ", description.Names)).IsEqualTo("First, Child, Last, Second");
	}

	[Test]
	[Timeout(60_000)]
	public async Task ObjectsThatAreTheirOwnParentsDoNotHang(CancellationToken cancellationToken)
	{
		ModelTestGame game = new();
		ITransform first = game.CreateObject("First");
		ITransform second = game.CreateObject("Second", first);
		second.Children_C4P.Add(first);
		first.Father_C4P = second;
		game.AddLevels(second, game.AddMesh(second, game.CreateMesh("Mesh"), game.CreateMaterial("Wall")));
		game.AddSkinnedMesh(first, game.CreateMesh("Body"), second).MaterialsP.Add(null);

		SceneDescription description = await Task.Run(() => SceneDescription.Build(first), cancellationToken).WaitAsync(cancellationToken);

		await Assert.That(string.Join(", ", description.Names)).IsEqualTo("First, Second");
	}

	[Test]
	public async Task ThousandsOfLevelsAreFine()
	{
		const int Depth = 5000;
		ModelTestGame game = new();
		ITransform root = game.CreateObject("0", null, Vector3.UnitX);
		ITransform last = root;
		for (int i = 1; i < Depth; i++)
		{
			last = game.CreateObject(i.ToString(), last, Vector3.UnitX);
		}

		SceneDescription description = SceneDescription.Build(root);

		using (Assert.Multiple())
		{
			await Assert.That(description.Names.Length).IsEqualTo(Depth);
			await Assert.That(description.GetPlace((Depth - 1).ToString())).IsEqualTo(new Vector3(Depth, 0, 0));
		}
	}

	/// <summary>
	/// An uneven scale above a rotation makes a matrix that is not a place, a rotation and a scale any more.
	/// </summary>
	[Test]
	public async Task PlacesAreRightBelowAnUnevenScale()
	{
		ModelTestGame game = new();
		Quaternion quarter = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);
		ITransform root = game.CreateObject("Root", null, new Vector3(10, 0, 0), null, new Vector3(2, 3, 4));
		ITransform turned = game.CreateObject("Turned", root, new Vector3(1, 1, 1), quarter, new Vector3(1, 1, 5));
		game.CreateObject("Leaf", turned, new Vector3(0, 0, 1));

		SceneDescription description = SceneDescription.Build(root);

		// Leaf: its z axis is 5 long and points along the x axis of the root, which is 2 long.
		using (Assert.Multiple())
		{
			await Assert.That(description.GetPlace("Turned")).IsEqualTo(new Vector3(12, 3, 4));
			await Assert.That(Vector3.Distance(description.GetPlace("Leaf"), new Vector3(22, 3, 4))).IsLessThan(1e-5f);
			await Assert.That(Vector3.Distance(description.Transform("Leaf", new Vector3(1, 1, 0)), new Vector3(22, 6, 0))).IsLessThan(1e-5f).Because("the x axis points along minus z of the root");
		}
	}

	[Test]
	public async Task ANameThatNobodyCanReadIsCut()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject(new string('a', 2_000_000));
		// The 300th character is the first half of this one.
		game.CreateObject($"{new string('b', 299)}\U0001F697{new string('c', 50)}", root);
		game.CreateObject("ü", root);

		SceneDescription description = SceneDescription.Build(root);

		using (Assert.Multiple())
		{
			await Assert.That(description.Names[0]).IsEqualTo(new string('a', 300));
			await Assert.That(description.Names[1]).IsEqualTo(new string('b', 299));
			await Assert.That(description.Names[2]).IsEqualTo("ü");
		}
	}

	[Test]
	public async Task BrokenNumbersDoNotReachTheBrowser()
	{
		ModelTestGame game = new();
		ITransform root = game.CreateObject("Root", null, new Vector3(float.NaN, float.PositiveInfinity, 1));

		SceneDescription description = SceneDescription.Build(root);

		await Assert.That(description.Worlds[0].All(float.IsFinite)).IsTrue();
	}

	[Test]
	public async Task AnEmptySceneHasADescription()
	{
		SceneDescription description = SceneDescription.Build();

		using (Assert.Multiple())
		{
			await Assert.That(description.Names).IsEmpty();
			await Assert.That(description.Header.GetProperty("name").GetString()).IsEqualTo("Prefab");
			await Assert.That(description.Header.GetProperty("prefab").GetBoolean()).IsTrue();
			await Assert.That(description.Header.GetProperty("token").GetString()!.Length).IsEqualTo(16);
		}
	}
}
