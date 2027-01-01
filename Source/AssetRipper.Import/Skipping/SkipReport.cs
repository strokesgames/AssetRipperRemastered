using AssetRipper.Assets;
using AssetRipper.Assets.Bundles;
using AssetRipper.Assets.Collections;
using AssetRipper.Import.AssetCreation;
using AssetRipper.Import.Logging;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace AssetRipper.Import.Skipping;

/// <summary>
/// Collects what was left out while a game was loaded or exported, and keeps one bad asset from ending the work on the others.
/// </summary>
/// <remarks>
/// Everything that is left out is logged as one error. The report can be used by several threads at once.
/// </remarks>
public sealed class SkipReport
{
	private static readonly ConditionalWeakTable<GameBundle, SkipReport> LoadingReports = new();
	private static readonly ConditionalWeakTable<GameBundle, SkipReport> ExportReports = new();

	private readonly Lock gate = new();
	private readonly List<SkippedItem> items = [];
	private readonly HashSet<SkippedItem> itemsAddedOnce = [];
	private readonly LogCategory category;

	/// <param name="category">The category of the log messages.</param>
	public SkipReport(LogCategory category)
	{
		this.category = category;
	}

	/// <summary>
	/// The number of things that were left out so far.
	/// </summary>
	public int Count
	{
		get
		{
			lock (gate)
			{
				return items.Count;
			}
		}
	}

	/// <summary>
	/// Gets the report about loading and processing a game. It lives as long as the game.
	/// </summary>
	public static SkipReport ForLoading(GameBundle gameBundle)
	{
		return LoadingReports.GetValue(gameBundle, static _ => new SkipReport(LogCategory.Processing));
	}

	/// <summary>
	/// Gets the report about loading and processing the game that contains <paramref name="asset"/>.
	/// </summary>
	public static SkipReport ForLoading(IUnityObjectBase asset)
	{
		return GetGameBundle(asset) is { } gameBundle ? ForLoading(gameBundle) : new SkipReport(LogCategory.Processing);
	}

	/// <summary>
	/// Makes <paramref name="report"/>, which was started before there was a bundle, the loading report of <paramref name="gameBundle"/>.
	/// </summary>
	public static void SetForLoading(GameBundle gameBundle, SkipReport report)
	{
		LoadingReports.AddOrUpdate(gameBundle, report);
	}

	/// <summary>
	/// Starts a new report for an export of <paramref name="gameBundle"/>. A loaded game can be exported more than once.
	/// </summary>
	public static SkipReport StartExport(GameBundle gameBundle)
	{
		SkipReport report = new(LogCategory.Export);
		ExportReports.AddOrUpdate(gameBundle, report);
		return report;
	}

	/// <summary>
	/// Gets the report about the current or most recent export of <paramref name="gameBundle"/>.
	/// </summary>
	public static SkipReport ForExport(GameBundle gameBundle)
	{
		return ExportReports.GetValue(gameBundle, static _ => new SkipReport(LogCategory.Export));
	}

	/// <summary>
	/// Gets the report about the current or most recent export of the game that contains <paramref name="asset"/>.
	/// </summary>
	public static SkipReport ForExport(IUnityObjectBase asset)
	{
		return GetGameBundle(asset) is { } gameBundle ? ForExport(gameBundle) : new SkipReport(LogCategory.Export);
	}

	/// <summary>
	/// Gets the game that contains <paramref name="asset"/>, or null if its file is still being loaded.
	/// </summary>
	internal static GameBundle? GetGameBundle(IUnityObjectBase asset)
	{
		Bundle bundle = asset.Collection.Bundle;
		while (bundle.Parent is { } parent)
		{
			bundle = parent;
		}
		return bundle as GameBundle;
	}

	/// <summary>
	/// Gets the first items, in the order in which they were added.
	/// </summary>
	/// <param name="limit">The largest number of items to get.</param>
	public SkippedItem[] GetItems(int limit = int.MaxValue)
	{
		lock (gate)
		{
			return items.Take(limit).ToArray();
		}
	}

	/// <summary>
	/// Adds an item and logs it.
	/// </summary>
	/// <param name="item">What was left out.</param>
	/// <param name="exception">The exception that is logged with it, or null.</param>
	public void Add(SkippedItem item, Exception? exception = null)
	{
		lock (gate)
		{
			items.Add(item);
		}
		if (exception is null)
		{
			Logger.Error(category, item.ToString());
		}
		else
		{
			Logger.Error(category, item.ToString(), exception);
		}
	}

	/// <summary>
	/// Adds the items of a report that logged them already.
	/// </summary>
	internal void Absorb(SkipReport? other)
	{
		if (other is null)
		{
			return;
		}
		SkippedItem[] added = other.GetItems();
		lock (gate)
		{
			items.AddRange(added);
		}
	}

	/// <summary>
	/// Adds something that <paramref name="step"/> could not handle, and logs it.
	/// </summary>
	/// <param name="thing">An asset, or anything else that <see cref="SkippedName"/> can name.</param>
	/// <param name="step">The step that was left out for it.</param>
	/// <param name="exception">Why the step failed.</param>
	public void Add(object thing, SkipStep step, Exception exception)
	{
		Add(new SkippedItem(SkippedName.Of(thing), SkippedName.OfFile(thing), step, exception.Message), exception);
	}

	/// <summary>
	/// Like <see cref="Add(object, SkipStep, Exception)"/>, but does nothing if the same was added before.
	/// </summary>
	public void AddOnce(object thing, SkipStep step, Exception exception)
	{
		SkippedItem item = new(SkippedName.Of(thing), SkippedName.OfFile(thing), step, exception.Message);
		bool isNew;
		lock (gate)
		{
			isNew = itemsAddedOnce.Add(item);
		}
		if (isNew)
		{
			Add(item, exception);
		}
	}

	/// <summary>
	/// Runs an action, and leaves it out when it throws because of what it works on.
	/// </summary>
	/// <param name="name">What the action works on.</param>
	/// <param name="file">The file it comes from, or null.</param>
	/// <param name="step">Describes the action.</param>
	/// <param name="action">The action.</param>
	/// <returns>True if the action finished.</returns>
	public bool Try(string name, string? file, SkipStep step, Action action)
	{
		try
		{
			action();
			return true;
		}
		catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
		{
			Add(new SkippedItem(name, file, step, ex.Message), ex);
			return false;
		}
	}

	/// <summary>
	/// Runs an action for one thing, and leaves it out when it throws.
	/// </summary>
	/// <param name="thing">An asset, or anything else that <see cref="SkippedName"/> can name.</param>
	/// <param name="step">Describes the action.</param>
	/// <param name="action">The action.</param>
	/// <returns>True if the action finished.</returns>
	public bool Run<T>(T thing, SkipStep step, Action<T> action) where T : notnull
	{
		try
		{
			action(thing);
			return true;
		}
		catch (Exception ex) when (SkippableFailure.IsSkippable(ex))
		{
			Add(thing, step, ex);
			return false;
		}
	}

	/// <summary>
	/// Runs an action for every thing. One for which it throws is left out, and the others are not affected.
	/// </summary>
	/// <param name="things">The assets, or anything else that <see cref="SkippedName"/> can name.</param>
	/// <param name="step">Describes the action.</param>
	/// <param name="action">The action.</param>
	/// <param name="onFailure">
	/// Called for everything that was left out, to give it a defined state, or null if it can stay as it is.
	/// It is called after the last action, because it can change the collections that <paramref name="things"/> is read from.
	/// </param>
	public void ForEach<T>(IEnumerable<T> things, SkipStep step, Action<T> action, Action<T>? onFailure = null) where T : notnull
	{
		List<T>? failed = null;
		foreach (T thing in things)
		{
			if (!Run(thing, step, action))
			{
				(failed ??= []).Add(thing);
			}
		}
		if (failed is not null && onFailure is not null)
		{
			failed.ForEach(onFailure);
		}
	}

	/// <summary>
	/// Like <see cref="ForEach"/>, but on several threads.
	/// </summary>
	public void ParallelForEach<T>(IEnumerable<T> things, SkipStep step, Action<T> action, Action<T>? onFailure = null) where T : notnull
	{
		ConcurrentBag<T> failed = [];
		Parallel.ForEach(things, thing =>
		{
			if (!Run(thing, step, action))
			{
				failed.Add(thing);
			}
		});
		if (onFailure is not null)
		{
			foreach (T thing in failed)
			{
				onFailure(thing);
			}
		}
	}

	/// <summary>
	/// Replaces an asset whose processing stopped halfway with a <see cref="SkippedObject"/>.
	/// </summary>
	/// <remarks>
	/// References to it then find nothing, exactly like references to an asset that could not be read,
	/// so no later step can use the half processed asset and it is not exported.
	/// </remarks>
	public static void TakeOut(IUnityObjectBase asset)
	{
		AssetCollection collection = asset.Collection;
		if (collection.Assets.TryGetValue(asset.PathID, out IUnityObjectBase? current) && ReferenceEquals(current, asset))
		{
			collection.ReplaceAsset(new SkippedObject(asset.AssetInfo, SkippedName.GetName(asset)));
		}
	}

	/// <summary>
	/// Logs how many things the report contains, if any.
	/// </summary>
	/// <param name="what">What happened to them, such as "left out while exporting the game".</param>
	public void LogCount(string what)
	{
		int count = Count;
		if (count > 0)
		{
			Logger.Error(category, $"{count} {(count == 1 ? "thing was" : "things were")} {what}; see the errors above.");
		}
	}
}
