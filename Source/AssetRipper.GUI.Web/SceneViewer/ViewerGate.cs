using AssetRipper.GUI.Web.ExportJobs;

namespace AssetRipper.GUI.Web.SceneViewer;

/// <summary>
/// Lets only a few requests of the scene viewer work at the same time, because each one can need a lot of memory and time.
/// </summary>
/// <param name="isExporting">Whether an export runs. The export goes first, so then there is only one request at a time.</param>
internal sealed class ViewerGate(Func<bool> isExporting)
{
	private const int MaxRequests = 4;

	private readonly SemaphoreSlim all = new(MaxRequests);
	private readonly SemaphoreSlim besideExport = new(1);

	/// <summary>
	/// The gate that all requests share.
	/// </summary>
	public static ViewerGate Shared { get; } = new(static () => ExportJobRunner.Shared.GetStatus().IsActive);

	/// <summary>
	/// Waits for a place.
	/// </summary>
	/// <param name="cancellationToken">Stops the waiting when nobody wants the answer anymore.</param>
	/// <returns>The place. Dispose it when the answer is written.</returns>
	public async ValueTask<IDisposable> EnterAsync(CancellationToken cancellationToken)
	{
		bool single = isExporting();
		if (single)
		{
			await besideExport.WaitAsync(cancellationToken);
		}
		try
		{
			await all.WaitAsync(cancellationToken);
		}
		catch
		{
			if (single)
			{
				besideExport.Release();
			}
			throw;
		}
		return new Place(this, single);
	}

	private sealed class Place(ViewerGate gate, bool single) : IDisposable
	{
		private bool isFree;

		public void Dispose()
		{
			if (Interlocked.Exchange(ref isFree, true))
			{
				return;
			}
			gate.all.Release();
			if (single)
			{
				gate.besideExport.Release();
			}
		}
	}
}
