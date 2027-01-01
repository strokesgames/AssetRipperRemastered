using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Metadata;
using AssetRipper.Assets.Traversal;
using AssetRipper.Primitives;
using System.Buffers;
using System.Globalization;
using System.Text.Json;

namespace AssetRipper.GUI.Web.SceneViewer;

/// <summary>
/// Writes the fields of an asset as JSON for the details of an object. The browser gets a list of names with a value, a link or more fields.
/// </summary>
/// <remarks>
/// JavaScript has only one kind of number. Every number that it could change is a text here, which are the ones with 64 bits and the ones
/// that are not finite.
/// </remarks>
internal sealed class FieldValueWalker : AssetWalker
{
	/// <summary>
	/// The most fields of one component. The rest is on the page of the asset.
	/// </summary>
	public const int MaxFields = 3000;
	/// <summary>
	/// The most entries of one list.
	/// </summary>
	public const int MaxEntries = 100;
	/// <summary>
	/// The most characters of one text. Some games have whole files in a field.
	/// </summary>
	public const int MaxTextLength = 10_000;

	private const string EnabledField = "m_Enabled";

	private readonly Utf8JsonWriter writer;
	private readonly AssetCollection collection;
	private readonly AssetLinks links;
	/// <summary>
	/// The numbers of the current entries in the open lists. A structure is open in the same way, but its fields have names.
	/// </summary>
	private readonly Stack<int> positions = new();
	/// <summary>
	/// The name of the next value, or null when it is an entry of a list.
	/// </summary>
	private string? name;
	/// <summary>
	/// Whether the next value is a key that is already used as the name of its value.
	/// </summary>
	private bool isKey;
	private int count;
	private bool isCut;
	private bool? isEnabled;

	private FieldValueWalker(Utf8JsonWriter writer, AssetCollection collection, AssetLinks links)
	{
		this.writer = writer;
		this.collection = collection;
		this.links = links;
	}

	/// <summary>
	/// Reads all fields of an asset.
	/// </summary>
	/// <param name="asset">A component, or the private copy of the fields of a script. Walking an <c>UnloadedStructure</c> would change the game.</param>
	/// <param name="collection">The collection that the pointers in the fields belong to.</param>
	/// <param name="links">Writes the links.</param>
	public static FieldValues Read(IUnityAssetBase asset, AssetCollection collection, AssetLinks links)
	{
		ArrayBufferWriter<byte> output = new();
		using Utf8JsonWriter writer = new(output);
		FieldValueWalker walker = new(writer, collection, links);
		writer.WriteStartArray();
		// These are the fields that the game has, with the names that Unity gives them. A project has more, and what an export writes into
		// those is made up.
		asset.WalkRelease(walker);
		writer.WriteEndArray();
		writer.Flush();
		return new FieldValues(output.WrittenMemory, walker.isCut, walker.isEnabled);
	}

	/// <inheritdoc/>
	public override bool EnterAsset(IUnityAssetBase asset)
	{
		if (positions.Count == 0)
		{
			// The fields of the asset itself are the whole answer.
			positions.Push(0);
			return true;
		}
		return TryOpen(null);
	}

	/// <inheritdoc/>
	public override void ExitAsset(IUnityAssetBase asset)
	{
		if (positions.Count == 1)
		{
			positions.Pop();
			return;
		}
		Close();
	}

	/// <inheritdoc/>
	public override bool EnterField(IUnityAssetBase asset, string name)
	{
		this.name = name;
		return true;
	}

	/// <inheritdoc/>
	public override void ExitField(IUnityAssetBase asset, string name)
	{
		this.name = null;
	}

	/// <inheritdoc/>
	public override bool EnterList<T>(IReadOnlyList<T> list)
	{
		if (typeof(T) == typeof(byte))
		{
			WriteBytes(list.Count);
			return false;
		}
		return TryOpen(list.Count);
	}

	/// <inheritdoc/>
	public override void DivideList<T>(IReadOnlyList<T> list)
	{
		MoveToNextEntry();
	}

	/// <inheritdoc/>
	public override void ExitList<T>(IReadOnlyList<T> list)
	{
		Close();
	}

	/// <inheritdoc/>
	public override bool EnterDictionary<TKey, TValue>(IReadOnlyCollection<KeyValuePair<TKey, TValue>> dictionary)
	{
		return TryOpen(dictionary.Count);
	}

	/// <inheritdoc/>
	public override void DivideDictionary<TKey, TValue>(IReadOnlyCollection<KeyValuePair<TKey, TValue>> dictionary)
	{
		MoveToNextEntry();
	}

	/// <inheritdoc/>
	public override void ExitDictionary<TKey, TValue>(IReadOnlyCollection<KeyValuePair<TKey, TValue>> dictionary)
	{
		Close();
	}

	/// <inheritdoc/>
	public override bool EnterDictionaryPair<TKey, TValue>(KeyValuePair<TKey, TValue> pair)
	{
		if (!IsText<TKey>())
		{
			return EnterPair(pair);
		}
		if (positions.Peek() >= MaxEntries)
		{
			return false;
		}
		name = AssetLinks.Shorten(pair.Key.ToString() ?? "");
		isKey = true;
		return true;
	}

	/// <inheritdoc/>
	public override void ExitDictionaryPair<TKey, TValue>(KeyValuePair<TKey, TValue> pair)
	{
		if (!IsText<TKey>())
		{
			ExitPair(pair);
			return;
		}
		name = null;
	}

	/// <inheritdoc/>
	public override bool EnterPair<TKey, TValue>(KeyValuePair<TKey, TValue> pair)
	{
		if (!TryOpen(null))
		{
			return false;
		}
		name = "key";
		return true;
	}

	/// <inheritdoc/>
	/// <remarks>
	/// Pairs in the fields of a script call this also between a key and a value of a dictionary.
	/// </remarks>
	public override void DividePair<TKey, TValue>(KeyValuePair<TKey, TValue> pair)
	{
		if (isKey)
		{
			isKey = false;
			return;
		}
		name = "value";
	}

	/// <inheritdoc/>
	public override void ExitPair<TKey, TValue>(KeyValuePair<TKey, TValue> pair)
	{
		Close();
	}

	/// <inheritdoc/>
	public override void VisitPrimitive<T>(T value)
	{
		if (positions.Count == 1 && name is EnabledField)
		{
			isEnabled = value switch
			{
				bool boolean => boolean,
				byte number => number != 0,
				_ => null,
			};
		}
		if (value is byte[] bytes)
		{
			WriteBytes(bytes.Length);
			return;
		}
		if (!TryStartEntry())
		{
			return;
		}
		writer.WritePropertyName("v"u8);
		switch (value)
		{
			case bool boolean:
				writer.WriteBooleanValue(boolean);
				break;
			case sbyte or short or int:
				writer.WriteNumberValue(Convert.ToInt32(value, CultureInfo.InvariantCulture));
				break;
			case byte or ushort or uint:
				writer.WriteNumberValue(Convert.ToUInt32(value, CultureInfo.InvariantCulture));
				break;
			case float number when float.IsFinite(number):
				writer.WriteNumberValue(number);
				break;
			case double number when double.IsFinite(number):
				writer.WriteNumberValue(number);
				break;
			case IFormattable formattable:
				writer.WriteStringValue(formattable.ToString(null, CultureInfo.InvariantCulture));
				break;
			default:
				WriteText(value.ToString() ?? "");
				break;
		}
		writer.WriteEndObject();
	}

	/// <inheritdoc/>
	public override void VisitPPtr<TAsset>(PPtr<TAsset> pptr)
	{
		if (!TryStartEntry())
		{
			return;
		}
		if (pptr.PathID == 0)
		{
			writer.WriteNull("a"u8);
		}
		else if (AssetLinks.Find(collection, pptr.FileID, pptr.PathID) is { } asset)
		{
			writer.WritePropertyName("a"u8);
			links.Write(writer, asset);
		}
		else
		{
			// Null would say that there was never anything.
			writer.WriteString("v"u8, $"Not in the loaded files (file {pptr.FileID}, asset {pptr.PathID})");
		}
		writer.WriteEndObject();
	}

	private static bool IsText<T>()
	{
		return typeof(T) == typeof(string) || typeof(T) == typeof(Utf8String);
	}

	/// <summary>
	/// Starts the object for the next value, with its name.
	/// </summary>
	/// <returns>False when the value has to be left out.</returns>
	private bool TryStartEntry()
	{
		// The entries of a list have no names. The browser knows the length of a list, so it can say how many of them it did not get.
		if (isKey || (name is null && positions.Peek() >= MaxEntries))
		{
			return false;
		}
		if (count >= MaxFields)
		{
			isCut = true;
			return false;
		}
		count++;
		writer.WriteStartObject();
		writer.WriteString("n"u8, name ?? positions.Peek().ToString(CultureInfo.InvariantCulture));
		name = null;
		return true;
	}

	/// <summary>
	/// Starts a value that has fields or entries.
	/// </summary>
	/// <param name="length">The length of a list, or null for something else.</param>
	private bool TryOpen(int? length)
	{
		if (!TryStartEntry())
		{
			return false;
		}
		if (length.HasValue)
		{
			writer.WriteNumber("l"u8, length.Value);
		}
		writer.WriteStartArray("c"u8);
		positions.Push(0);
		return true;
	}

	private void Close()
	{
		positions.Pop();
		name = null;
		writer.WriteEndArray();
		writer.WriteEndObject();
	}

	private void MoveToNextEntry()
	{
		positions.Push(positions.Pop() + 1);
	}

	private void WriteBytes(int length)
	{
		if (TryStartEntry())
		{
			writer.WriteString("v"u8, $"{length} bytes");
			writer.WriteEndObject();
		}
	}

	private void WriteText(string text)
	{
		isCut |= text.Length > MaxTextLength;
		writer.WriteStringValue(AssetLinks.Shorten(text, MaxTextLength));
	}
}

/// <summary>
/// The fields of a component, ready for the browser.
/// </summary>
/// <param name="Json">A JSON array.</param>
/// <param name="IsCut">Whether something was too much and is missing.</param>
/// <param name="IsEnabled">The value of the switch that Unity shows next to the name of a component, or null when it has none.</param>
internal readonly record struct FieldValues(ReadOnlyMemory<byte> Json, bool IsCut, bool? IsEnabled)
{
	/// <summary>
	/// No fields.
	/// </summary>
	public static FieldValues None { get; } = new("[]"u8.ToArray(), false, null);
}
