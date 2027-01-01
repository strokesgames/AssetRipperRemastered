using AssetRipper.Assets.Bundles;
using AssetRipper.IO.Files.ResourceFiles;

namespace AssetRipper.Assets.Tests;

/// <summary>
/// Files that a loaded game opens only when somebody needs them, while others use the same game.
/// </summary>
internal class ExternalResourceThreadTests
{
	private const string ResourceName = "sharedassets0.resource";

	/// <remarks>
	/// Reading any texture goes through this list, so an exception here was a texture that could not be read.
	/// </remarks>
	[Test]
	public async Task TheListCanBeReadWhileAFileIsAdded()
	{
		GameBundle bundle = new();
		bundle.AddResource(CreateResourceFile("level0.resource"));
		bundle.AddResource(CreateResourceFile("level1.resource"));
		bundle.ResourceProvider = new ResourceProvider(CreateResourceFile);

		List<string> names = [];
		foreach (ResourceFile resource in bundle.Resources)
		{
			names.Add(resource.Name);
			bundle.ResolveResource(ResourceName);
		}

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', names)).IsEqualTo("level0.resource level1.resource");
			await Assert.That(string.Join(' ', bundle.Resources.Select(resource => resource.Name))).IsEqualTo($"level0.resource level1.resource {ResourceName}");
		}
	}

	[Test]
	public async Task TwoThreadsOpenAFileOnce()
	{
		GameBundle bundle = new();
		ResourceFile? second = null;
		Thread thread = new(() => second = bundle.ResolveResource(ResourceName));
		thread.IsBackground = true;
		int count = 0;
		bundle.ResourceProvider = new ResourceProvider(name =>
		{
			if (Interlocked.Increment(ref count) == 1)
			{
				// Now both have seen that the file is not there.
				thread.Start();
				WaitUntilDoneOrBlocked(thread);
			}
			return CreateResourceFile(name);
		});

		ResourceFile? first = bundle.ResolveResource(ResourceName);
		thread.Join();

		using (Assert.Multiple())
		{
			await Assert.That(count).IsEqualTo(1);
			await Assert.That(first).IsNotNull();
			await Assert.That(second).IsSameReferenceAs(first);
			await Assert.That(bundle.Resources.Count).IsEqualTo(1);
		}
	}

	private static void WaitUntilDoneOrBlocked(Thread thread)
	{
		// Only a thread that waits for a lock stays in this state.
		int blocked = 0;
		while (blocked < 20 && !thread.Join(5))
		{
			blocked = thread.ThreadState.HasFlag(ThreadState.WaitSleepJoin) ? blocked + 1 : 0;
		}
	}

	private static ResourceFile CreateResourceFile(string name)
	{
		return new([], name, name);
	}

	private sealed class ResourceProvider(Func<string, ResourceFile> open) : IResourceProvider
	{
		public ResourceFile? FindResource(string identifier)
		{
			return open(identifier);
		}
	}
}
