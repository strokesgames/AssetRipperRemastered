using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;
using System.Text;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Recognizes the C++ type in which the runtime throws an exception object: a structure with nothing but the reference.
/// </summary>
/// <remarks>
/// C++ keeps the names of types that are thrown or caught, because the search for a handler compares them. They are in every binary,
/// also in one without symbols.
/// </remarks>
internal sealed class ExceptionWrappers
{
	private const string WindowsName = ".?AUIl2CppExceptionWrapper@@";
	private const string ItaniumName = "22Il2CppExceptionWrapper";
	private const int PointerSize = 8;

	private readonly INativeImage image;

	public ExceptionWrappers(INativeImage image)
	{
		this.image = image;
	}

	/// <summary>
	/// Whether the description of a type is that of the wrapper.
	/// </summary>
	/// <param name="description">The address of a <c>TypeDescriptor</c> on Windows and of a <c>std::type_info</c> everywhere else.</param>
	public bool IsWrapper(ulong description)
	{
		if (image.Platform is NativePlatform.Windows)
		{
			// The name follows two pointers.
			return IsText(description + 2 * PointerSize, WindowsName);
		}
		ImageCursor cursor = new(image, description + PointerSize);
		ulong name = cursor.ReadUInt64();
		return cursor.IsValid && IsText(name, ItaniumName);
	}

	/// <summary>
	/// Whether the description of something that is thrown says that it is a wrapper and nothing else.
	/// </summary>
	/// <param name="description">
	/// The second argument of the C++ function that throws: the address of a <c>_ThrowInfo</c> on Windows and of a <c>std::type_info</c>
	/// everywhere else.
	/// </param>
	public bool IsThrownWrapper(ulong description)
	{
		if (image.Platform is not NativePlatform.Windows)
		{
			return IsWrapper(description);
		}
		// The addresses are relative to the start of the image: the list of all types by which it can be caught, and in it the first one.
		ImageCursor thrown = new(image, description + 3 * sizeof(uint));
		uint list = thrown.ReadUInt32();
		if (!thrown.IsValid || list == 0)
		{
			return false;
		}
		ImageCursor types = new(image, image.BaseAddress + list);
		uint count = types.ReadUInt32();
		ImageCursor type = new(image, image.BaseAddress + types.ReadUInt32() + sizeof(uint));
		uint descriptor = type.ReadUInt32();
		return types.IsValid && type.IsValid && count == 1 && IsWrapper(image.BaseAddress + descriptor);
	}

	private bool IsText(ulong address, string text)
	{
		Span<byte> bytes = stackalloc byte[text.Length + 1];
		return image.TryRead(address, bytes) && bytes[^1] == 0 && Encoding.ASCII.GetString(bytes[..^1]) == text;
	}
}
