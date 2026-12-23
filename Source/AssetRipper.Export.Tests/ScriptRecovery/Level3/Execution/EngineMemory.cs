using System.Runtime.InteropServices;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// The memory of the engine that its objects point to.
/// </summary>
/// <remarks>
/// The code of the engine reads the number of an object from there. An address of nothing would end the process.
/// </remarks>
internal static class EngineMemory
{
	private const int Size = 64;
	private const int Count = 1024;

	/// <summary>
	/// The place of the number inside the memory of an object.
	/// </summary>
	public const int NumberOffset = 8;

	private static readonly IntPtr Memory = Allocate();

	/// <summary>
	/// The address of an object, which never changes.
	/// </summary>
	public static IntPtr GetAddress(int number)
	{
		return Memory + number % Count * Size;
	}

	private static IntPtr Allocate()
	{
		IntPtr memory = Marshal.AllocHGlobal(Size * Count);
		for (int i = 0; i < Size * Count; i += sizeof(int))
		{
			Marshal.WriteInt32(memory, i, i % Size == NumberOffset ? 100 + i / Size : 0);
		}
		return memory;
	}
}
