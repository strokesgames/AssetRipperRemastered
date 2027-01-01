using AssetRipper.Assets;
using AssetRipper.Assets.Traversal;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.IO.Endian;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using System.Buffers.Binary;
using System.Text;

namespace AssetRipper.Export.Modules.Models.Viewing;

/// <summary>
/// Looks for some texts in the fields of scripts.
/// </summary>
/// <remarks>
/// A scene can have ten thousands of scripts, and most of them were not read yet. For them, the bytes of the fields are enough:
/// a text is its length and then its characters, and it starts at a multiple of 4.
/// </remarks>
internal sealed class ScriptTexts
{
	private readonly HashSet<string> texts;

	/// <summary>
	/// How many bytes the texts have. All others do not have to be read.
	/// </summary>
	private readonly HashSet<int> lengths;

	/// <param name="texts">The texts. The case does not matter.</param>
	public ScriptTexts(IEnumerable<string> texts)
	{
		this.texts = new HashSet<string>(texts, StringComparer.OrdinalIgnoreCase);
		lengths = this.texts.Select(Encoding.UTF8.GetByteCount).ToHashSet();
	}

	/// <summary>
	/// Finds the texts that a script has as the whole content of a field.
	/// </summary>
	public IEnumerable<string> Find(IMonoBehaviour behaviour)
	{
		switch (behaviour.Structure)
		{
			case null:
				return [];
			case UnloadedStructure unloaded:
				return Find(unloaded.StructureData, behaviour.Collection.EndianType);
			case { } structure:
				Walker walker = new(texts);
				structure.WalkStandard(walker);
				return walker.Found;
		}
	}

	private List<string> Find(ReadOnlySpan<byte> data, EndianType endian)
	{
		List<string> found = [];
		for (int i = 0; i <= data.Length - sizeof(int); i += sizeof(int))
		{
			int length = endian is EndianType.LittleEndian ? BinaryPrimitives.ReadInt32LittleEndian(data[i..]) : BinaryPrimitives.ReadInt32BigEndian(data[i..]);
			if (length <= data.Length - i - sizeof(int)
				&& lengths.Contains(length)
				&& texts.TryGetValue(Encoding.UTF8.GetString(data.Slice(i + sizeof(int), length)), out string? known))
			{
				found.Add(known);
			}
		}
		return found;
	}

	private sealed class Walker(HashSet<string> texts) : AssetWalker
	{
		public List<string> Found { get; } = [];

		public override void VisitPrimitive<T>(T value)
		{
			string? text = value switch
			{
				Utf8String utf8 => utf8.String,
				string characters => characters,
				_ => null,
			};
			if (text is not null && texts.TryGetValue(text, out string? known))
			{
				Found.Add(known);
			}
		}
	}
}
