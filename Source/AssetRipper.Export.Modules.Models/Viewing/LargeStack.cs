using System.Runtime.ExceptionServices;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Runs code that goes down a hierarchy with recursion.
/// </summary>
/// <remarks>
/// A web request has a stack of 1.5 MB or less. <see cref="GlbLevelBuilder"/> needs about 3.5 KB of it for each level, and a stack
/// overflow ends the whole program.
/// </remarks>
internal static class LargeStack
{
	private const int Size = 16 * 1024 * 1024;

	/// <summary>
	/// Runs a function on a thread of its own and waits for it.
	/// </summary>
	/// <returns>Its result. An exception comes out of here as well.</returns>
	public static T Run<T>(Func<T> function)
	{
		T? result = default;
		ExceptionDispatchInfo? exception = null;
		Thread thread = new(() =>
		{
			try
			{
				result = function();
			}
			catch (Exception ex)
			{
				exception = ExceptionDispatchInfo.Capture(ex);
			}
		}, Size);
		thread.IsBackground = true;
		thread.Start();
		thread.Join();
		exception?.Throw();
		return result!;
	}
}
