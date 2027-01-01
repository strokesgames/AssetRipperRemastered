using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.GUI.Web.SceneViewer;

namespace AssetRipper.GUI.Web.Tests.SceneViewer;

/// <summary>
/// How long scenes are kept and who waits for whom.
/// </summary>
internal class ViewerGameTests
{
	private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

	[Test]
	public async Task SceneIsBuiltOnceForEverybodyWhoAsks()
	{
		ViewerTestGame game = new();
		object key = new();
		using ManualResetEventSlim isAllowed = new();
		int builds = 0;
		ViewerScene Build()
		{
			Interlocked.Increment(ref builds);
			isAllowed.Wait(Timeout);
			return CreateScene();
		}

		Task<ViewerScene> first = game.Viewer.GetSceneAsync(key, Build);
		Task<ViewerScene> second = game.Viewer.GetSceneAsync(key, Build);
		isAllowed.Set();
		ViewerScene[] scenes = await Task.WhenAll(first, second).WaitAsync(Timeout);

		using (Assert.Multiple())
		{
			await Assert.That(builds).IsEqualTo(1);
			await Assert.That(ReferenceEquals(scenes[0], scenes[1])).IsTrue();
		}
	}

	[Test]
	public async Task FailedBuildIsTriedAgain()
	{
		ViewerTestGame game = new();
		object key = new();

		await Assert.That(async () => await game.Viewer.GetSceneAsync(key, static () => throw new InvalidDataException())).Throws<InvalidDataException>();
		ViewerScene scene = CreateScene();

		await Assert.That(ReferenceEquals(await game.Viewer.GetSceneAsync(key, () => scene), scene)).IsTrue();
	}

	[Test]
	public async Task OnlyTheScenesThatWereUsedLastAreKept()
	{
		ViewerTestGame game = new();
		List<ViewerScene> scenes = [];
		for (int i = 0; i < ViewerGame.MaxScenes; i++)
		{
			scenes.Add(await game.Viewer.GetSceneAsync(new object(), CreateScene));
		}

		// Somebody still looks at the oldest one.
		game.Viewer.FindScene(scenes[0].Token);
		await game.Viewer.GetSceneAsync(new object(), CreateScene);

		using (Assert.Multiple())
		{
			await Assert.That(game.Viewer.FindScene(scenes[0].Token)).IsNotNull();
			await Assert.That(game.Viewer.FindScene(scenes[1].Token)).IsNull();
			await Assert.That(game.Viewer.FindScene(scenes[2].Token)).IsNotNull();
		}
	}

	[Test]
	public async Task GameHasOneViewer()
	{
		ViewerTestGame game = new();

		using (Assert.Multiple())
		{
			await Assert.That(ReferenceEquals(ViewerGame.Get(game.GameData), ViewerGame.Get(game.GameData))).IsTrue();
			await Assert.That(ReferenceEquals(ViewerGame.Get(game.GameData), new ViewerTestGame().Viewer)).IsFalse();
		}
	}

	[Test]
	[Arguments(false, 4)]
	[Arguments(true, 1)]
	public async Task OnlyAFewRequestsWorkAtTheSameTime(bool isExporting, int expected)
	{
		ViewerGate gate = new(() => isExporting);
		List<IDisposable> places = [];
		for (int i = 0; i < expected; i++)
		{
			places.Add(await gate.EnterAsync(CancellationToken.None).AsTask().WaitAsync(Timeout));
		}

		Task<IDisposable> next = gate.EnterAsync(CancellationToken.None).AsTask();
		bool hadToWait = !next.IsCompleted;
		places[0].Dispose();
		places[0].Dispose();
		using IDisposable place = await next.WaitAsync(Timeout);
		bool isFull = !gate.EnterAsync(CancellationToken.None).IsCompleted;

		using (Assert.Multiple())
		{
			await Assert.That(hadToWait).IsTrue();
			await Assert.That(isFull).IsTrue().Because("a place that is given back twice counts once");
		}
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task WhoGivesUpWaitingTakesNoPlace(bool exportStarts)
	{
		bool isExporting = false;
		ViewerGate gate = new(() => isExporting);
		List<IDisposable> places = [];
		for (int i = 0; i < 4; i++)
		{
			places.Add(await gate.EnterAsync(CancellationToken.None));
		}
		isExporting = exportStarts;
		using CancellationTokenSource source = new();
		Task<IDisposable> waiting = gate.EnterAsync(source.Token).AsTask();

		await source.CancelAsync();

		await Assert.That(async () => await waiting).Throws<OperationCanceledException>();
		places[0].Dispose();
		using IDisposable place = await gate.EnterAsync(CancellationToken.None).AsTask().WaitAsync(Timeout);
		await Assert.That(place).IsNotNull();
	}

	private static ViewerScene CreateScene()
	{
		return ViewerSceneBuilder.Build("Level", false, [], []);
	}
}
