using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// The handlers of an ELF image, from the language-specific data that C++ compilers write (<c>.gcc_except_table</c>).
/// </summary>
/// <remarks>
/// A list says for each range of calls where an exception from it goes on, the landing pad, and which types are caught there. The runtime
/// passes the number of the type to the landing pad. Only exceptions of the runtime of IL2CPP matter, so a landing pad that also has
/// something to do for others gets the number of the wrapper here, and the rest of it is never reached.
/// </remarks>
internal sealed class ElfHandlerTable : IHandlerTable
{
	private const byte Omitted = 0xFF;
	private const byte Relative = 0x10;
	private const byte Indirect = 0x80;
	private const int MaximumActions = 32;

	private readonly INativeImage image;
	private readonly ExceptionWrappers wrappers;

	public ElfHandlerTable(INativeImage image)
	{
		this.image = image;
		wrappers = new ExceptionWrappers(image);
	}

	/// <inheritdoc/>
	public FunctionHandlers? Read(UnwindEntry entry, IReadOnlyList<InternalCallCopy>? copies = null)
	{
		if (entry.Ranges is not [CodeRange function] || entry.Information == 0)
		{
			return null;
		}
		ImageCursor cursor = new(image, entry.Information);
		byte baseForm = cursor.ReadByte();
		byte typeForm = cursor.ReadByte();
		// The landing pads count from the start of the function in every known compiler.
		if (baseForm != Omitted)
		{
			return null;
		}
		ulong types = typeForm == Omitted ? 0 : cursor.ReadVariable();
		types = types == 0 ? 0 : cursor.Position + types;
		byte siteForm = cursor.ReadByte();
		ulong size = cursor.ReadVariable();
		ulong actions = cursor.Position + size;
		if (!cursor.IsValid || size > function.Length * 16UL + 16)
		{
			return null;
		}
		List<ProtectedRange> ranges = [];
		List<NativeHandler> handlers = [];
		while (cursor.IsValid && cursor.Position < actions)
		{
			ulong? start = ReadNumber(cursor, siteForm);
			ulong? length = ReadNumber(cursor, siteForm);
			ulong? pad = ReadNumber(cursor, siteForm);
			ulong action = cursor.ReadVariable();
			if (start is null || length is null || pad is null || start + length > function.Length || pad >= function.Length)
			{
				return null;
			}
			int number = pad == 0 ? ProtectedRange.None : FindHandler(handlers, function.Start + pad.Value, FindSelector(actions, action, types, typeForm));
			ranges.Add(new ProtectedRange(function.Start + start.Value, function.Start + start.Value + length.Value, number));
		}
		return cursor.IsValid && cursor.Position == actions && AreInOrder(ranges) && handlers.Count <= HandlerDistances.MaximumCount
			? new FunctionHandlers([.. handlers], [], ranges, false)
			: null;
	}

	private static bool AreInOrder(List<ProtectedRange> ranges)
	{
		return Enumerable.Range(1, int.Max(ranges.Count - 1, 0)).All(i => ranges[i - 1].End <= ranges[i].Start);
	}

	/// <summary>
	/// The number of the handler at a landing pad, which is new if no range before led there.
	/// </summary>
	private static int FindHandler(List<NativeHandler> handlers, ulong address, uint? selector)
	{
		if (selector is null)
		{
			return ProtectedRange.Unknown;
		}
		int known = handlers.FindIndex(h => h.Address == address);
		if (known >= 0)
		{
			return handlers[known].Selector == selector ? known : ProtectedRange.Unknown;
		}
		handlers.Add(new NativeHandler(handlers.Count, address, selector.Value, null));
		return handlers.Count - 1;
	}

	/// <summary>
	/// What the landing pad gets for an exception of IL2CPP, or null if that is not known.
	/// </summary>
	private uint? FindSelector(ulong actions, ulong action, ulong types, byte typeForm)
	{
		// The numbers count from 1, and 0 stands for none.
		ulong position = action == 0 ? 0 : actions + action - 1;
		for (int i = 0; i < MaximumActions && position != 0; i++)
		{
			ImageCursor cursor = new(image, position);
			long filter = cursor.ReadSignedVariable();
			ulong place = cursor.Position;
			long next = cursor.ReadSignedVariable();
			if (!cursor.IsValid || filter < 0)
			{
				return null;
			}
			if (filter > 0)
			{
				return FindType(types, typeForm, (ulong)filter) is { } type && wrappers.IsWrapper(type) ? (uint)filter : null;
			}
			position = next == 0 ? 0 : unchecked(place + (ulong)next);
		}
		return position == 0 ? NativeHandler.Cleanup : null;
	}

	/// <summary>
	/// The address of the description of a type, or null. Zero stands for any type.
	/// </summary>
	private ulong? FindType(ulong types, byte form, ulong number)
	{
		int size = (form & 0x0F) switch
		{
			0x00 or 0x04 or 0x0C => sizeof(ulong),
			0x03 or 0x0B => sizeof(uint),
			_ => 0,
		};
		if (types == 0 || size == 0 || (form & 0x70) is not (0 or Relative) || number > uint.MaxValue)
		{
			return null;
		}
		ImageCursor cursor = new(image, types - number * (ulong)size);
		ulong place = cursor.Position;
		ulong value = size == sizeof(ulong) ? cursor.ReadUInt64() : (form & 0x0F) == 0x0B ? unchecked((ulong)(int)cursor.ReadUInt32()) : cursor.ReadUInt32();
		if (!cursor.IsValid || value == 0)
		{
			return null;
		}
		if ((form & 0x70) == Relative)
		{
			value = unchecked(value + place);
		}
		if ((form & Indirect) == 0)
		{
			return value;
		}
		ImageCursor pointer = new(image, value);
		ulong target = pointer.ReadUInt64();
		return pointer.IsValid ? target : null;
	}

	/// <summary>
	/// Reads a number that counts from the start of the function.
	/// </summary>
	private static ulong? ReadNumber(ImageCursor cursor, byte form)
	{
		return form switch
		{
			0x01 => cursor.ReadVariable(),
			0x03 => cursor.ReadUInt32(),
			0x0B => cursor.ReadUInt32() is var number and <= int.MaxValue ? number : null,
			_ => null,
		};
	}
}
