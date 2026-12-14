using AssetRipper.Assets;
using AssetRipper.Assets.Metadata;
using AssetRipper.Assets.Traversal;
using AssetRipper.Primitives;
using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Math = System.Math;

namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// Writes an asset, or one field of it, as compact JSON within a depth, list length and byte budget.
/// </summary>
/// <remarks>
/// <para>
/// It produces the same structure as the web interface's JSON view (<c>DefaultJsonWalker</c>), with these markers where
/// content was left out: lists end with <c>{"$more":N}</c>, byte arrays become <c>{"$bytes":N,"sha1":..,"head":..}</c>,
/// objects below the depth limit become <c>"{…}"</c>, long strings end with <c>…[+N chars]</c> and null references
/// become <c>null</c>. Once the byte budget is reached, further fields and list items are left out, so the output is
/// always valid JSON and only slightly larger than the budget.
/// </para>
/// <para>
/// With a field path such as <c>m_Materials[0]</c> or <c>m_SavedProperties.m_TexEnvs._MainTex</c>, only that value is
/// written. Path segments are field names, list or dictionary indices in brackets, string dictionary keys, and
/// <c>Key</c>/<c>Value</c> for pairs.
/// </para>
/// </remarks>
internal sealed class BoundedAssetJsonWalker : AssetWalker
{
	/// <summary>
	/// Byte arrays up to this length get a SHA-1 in their summary.
	/// </summary>
	private const int MaxHashedBytes = 64 * 1024 * 1024;

	private readonly ArrayBufferWriter<byte> buffer = new(1024);
	private readonly Utf8JsonWriter writer;
	private readonly IReadOnlyList<PathSegment> path;
	private readonly int maxDepth;
	private readonly int maxArrayItems;
	private readonly int maxBytes;
	private readonly int maxStringChars;
	private readonly IReadOnlySet<string>? excludedRootFields;
	private readonly Func<int, long, string?>? resolveReference;
	private readonly List<Frame> stack = [];
	private bool capturing;
	private int captureBase = -1;
	private int matched;
	private bool done;
	private bool pendingKey;
	private int outputDepth;

	/// <summary>
	/// Creates a walker.
	/// </summary>
	/// <param name="fieldPath">The field path to write, or null for the whole asset.</param>
	/// <param name="maxDepth">The deepest nesting of objects and lists that is written.</param>
	/// <param name="maxArrayItems">The most items written per list or dictionary.</param>
	/// <param name="maxBytes">The byte budget of the output.</param>
	/// <param name="maxStringChars">The longest string written in full.</param>
	/// <param name="excludedRootFields">Fields of the root asset that are left out, or null.</param>
	/// <param name="resolveReference">Turns a reference's fileID and pathID into an asset ID, or null.</param>
	public BoundedAssetJsonWalker(
		string? fieldPath = null,
		int maxDepth = 6,
		int maxArrayItems = 20,
		int maxBytes = 8192,
		int maxStringChars = McpText.DefaultMaxChars,
		IReadOnlySet<string>? excludedRootFields = null,
		Func<int, long, string?>? resolveReference = null)
	{
		path = string.IsNullOrEmpty(fieldPath) ? [] : PathSegment.Parse(fieldPath);
		this.maxDepth = Math.Max(1, maxDepth);
		this.maxArrayItems = Math.Max(0, maxArrayItems);
		this.maxBytes = Math.Max(64, maxBytes);
		this.maxStringChars = Math.Max(16, maxStringChars);
		this.excludedRootFields = excludedRootFields;
		this.resolveReference = resolveReference;
		writer = new Utf8JsonWriter(buffer, McpResponse.Options);
	}

	/// <summary>
	/// True if the requested value was found and written.
	/// </summary>
	public bool Found { get; private set; }

	/// <summary>
	/// Why the field path did not match, or null.
	/// </summary>
	public string? MissReason { get; private set; }

	/// <summary>
	/// The field names of the root asset, collected while following a field path.
	/// </summary>
	public List<string> RootFieldNames { get; } = [];

	/// <summary>
	/// The number of list and dictionary items left out.
	/// </summary>
	public int OmittedItems { get; private set; }

	/// <summary>
	/// The number of fields left out because the byte budget was reached.
	/// </summary>
	public int OmittedFields { get; private set; }

	/// <summary>
	/// The number of objects and lists cut at the depth limit.
	/// </summary>
	public int DepthCuts { get; private set; }

	/// <summary>
	/// The number of strings that were cut.
	/// </summary>
	public int CutStrings { get; private set; }

	/// <summary>
	/// The total length of the byte arrays that were summarized instead of written.
	/// </summary>
	public long SummarizedBytes { get; private set; }

	/// <summary>
	/// True if anything was left out.
	/// </summary>
	public bool Truncated => OmittedItems > 0 || OmittedFields > 0 || DepthCuts > 0 || CutStrings > 0;

	/// <summary>
	/// Walks <paramref name="asset"/> and returns the JSON, or null if a field path did not match.
	/// </summary>
	public byte[]? Write(IUnityAssetBase asset)
	{
		asset.WalkStandard(this);
		writer.Flush();
		if (!Found)
		{
			MissReason ??= path.Count > 0 ? $"No field '{path[0]}' in the asset." : "The asset wrote no data.";
			return null;
		}
		return buffer.WrittenSpan.ToArray();
	}

	/// <inheritdoc/>
	public override bool EnterAsset(IUnityAssetBase asset)
	{
		if (done)
		{
			return false;
		}
		if (!capturing)
		{
			if (stack.Count == 0)
			{
				if (path.Count == 0)
				{
					StartCapture();
					return EnterObjectOutput();
				}
				Push(new Frame(FrameKind.Asset, false));
				return true;
			}
			if (!NavigationSelectsValue())
			{
				return false;
			}
			if (matched == path.Count)
			{
				StartCapture();
				return EnterObjectOutput();
			}
			if (path[matched].IsIndex)
			{
				return Miss($"'{DescribeMatched()}' is an object, not a list.");
			}
			Push(new Frame(FrameKind.Asset, false));
			return true;
		}
		return BeginValue() && EnterObjectOutput();
	}

	/// <inheritdoc/>
	public override void ExitAsset(IUnityAssetBase asset)
	{
		Frame frame = Pop();
		if (frame.Output)
		{
			writer.WriteEndObject();
			outputDepth--;
			CheckCaptureEnd();
		}
	}

	/// <inheritdoc/>
	public override bool EnterField(IUnityAssetBase asset, string name)
	{
		if (!capturing && stack.Count == 1 && !stack[0].Output)
		{
			RootFieldNames.Add(name);
		}
		if (done)
		{
			return false;
		}
		if (!capturing)
		{
			Frame frame = stack[^1];
			if (!frame.FieldMatched && !path[matched].IsIndex && string.Equals(path[matched].Name, name, StringComparison.Ordinal))
			{
				matched++;
				frame.FieldMatched = true;
				return true;
			}
			return false;
		}
		if (stack.Count == captureBase + 1 && captureBase == 0 && excludedRootFields is not null && excludedRootFields.Contains(name))
		{
			return false;
		}
		if (OverBudget)
		{
			OmittedFields++;
			return false;
		}
		writer.WritePropertyName(name);
		return true;
	}

	/// <inheritdoc/>
	public override void ExitField(IUnityAssetBase asset, string name)
	{
		if (!capturing && stack.Count > 0 && stack[^1] is { Output: false, Kind: FrameKind.Asset, FieldMatched: true })
		{
			// The matching field was walked: the value was either written or the rest of the path did not match.
			done = true;
		}
	}

	/// <inheritdoc/>
	public override bool EnterList<T>(IReadOnlyList<T> list)
	{
		if (done)
		{
			return false;
		}
		if (!capturing)
		{
			if (stack.Count == 0 || !NavigationSelectsValue())
			{
				return false;
			}
			if (matched == path.Count)
			{
				StartCapture();
				return EnterListOutput(list);
			}
			PathSegment segment = path[matched];
			if (!segment.IsIndex)
			{
				return Miss($"'{DescribeMatched()}' is a list; use an index such as [0].");
			}
			if (segment.Index >= list.Count)
			{
				return Miss($"Index {segment.Index} is out of range: '{DescribeMatched()}' has {list.Count} items.");
			}
			matched++;
			Push(new Frame(FrameKind.List, false, count: list.Count, target: segment.Index));
			return true;
		}
		return BeginValue() && EnterListOutput(list);
	}

	/// <inheritdoc/>
	public override void DivideList<T>(IReadOnlyList<T> list)
	{
		stack[^1].Index++;
	}

	/// <inheritdoc/>
	public override void ExitList<T>(IReadOnlyList<T> list)
	{
		Frame frame = Pop();
		if (frame.Output)
		{
			WriteMoreItem(frame.Count - frame.Written);
			writer.WriteEndArray();
			outputDepth--;
			CheckCaptureEnd();
		}
		else
		{
			done = true;
		}
	}

	/// <inheritdoc/>
	public override bool EnterDictionary<TKey, TValue>(IReadOnlyCollection<KeyValuePair<TKey, TValue>> dictionary)
	{
		if (done)
		{
			return false;
		}
		bool stringKeys = IsString<TKey>();
		if (!capturing)
		{
			if (stack.Count == 0 || !NavigationSelectsValue())
			{
				return false;
			}
			if (matched == path.Count)
			{
				StartCapture();
				return EnterDictionaryOutput(dictionary.Count, stringKeys);
			}
			PathSegment segment = path[matched];
			if (segment.IsIndex)
			{
				if (segment.Index >= dictionary.Count)
				{
					return Miss($"Index {segment.Index} is out of range: '{DescribeMatched()}' has {dictionary.Count} entries.");
				}
				matched++;
				Push(new Frame(FrameKind.Dictionary, false, count: dictionary.Count, target: segment.Index));
				return true;
			}
			if (!stringKeys)
			{
				return Miss($"'{DescribeMatched()}' has non-string keys; use an index such as [0].");
			}
			matched++;
			Push(new Frame(FrameKind.Dictionary, false, count: dictionary.Count, targetKey: segment.Name));
			return true;
		}
		return BeginValue() && EnterDictionaryOutput(dictionary.Count, stringKeys);
	}

	/// <inheritdoc/>
	public override void DivideDictionary<TKey, TValue>(IReadOnlyCollection<KeyValuePair<TKey, TValue>> dictionary)
	{
		stack[^1].Index++;
	}

	/// <inheritdoc/>
	public override void ExitDictionary<TKey, TValue>(IReadOnlyCollection<KeyValuePair<TKey, TValue>> dictionary)
	{
		Frame frame = Pop();
		if (frame.Output)
		{
			int more = frame.Count - frame.Written;
			if (frame.StringKeys)
			{
				if (more > 0)
				{
					writer.WriteNumber("$more", more);
					OmittedItems += more;
				}
				writer.WriteEndObject();
			}
			else
			{
				WriteMoreItem(more);
				writer.WriteEndArray();
			}
			outputDepth--;
			CheckCaptureEnd();
		}
		else
		{
			if (!Found && frame.TargetKey is not null)
			{
				// The key was counted as matched when the dictionary was entered.
				Miss($"'{PathSegment.Format(path.Take(matched - 1))}' has no key '{frame.TargetKey}'.");
			}
			done = true;
		}
	}

	/// <inheritdoc/>
	public override bool EnterDictionaryPair<TKey, TValue>(KeyValuePair<TKey, TValue> pair)
	{
		if (done)
		{
			return false;
		}
		Frame dictionary = stack[^1];
		if (!dictionary.Output)
		{
			bool selected = dictionary.TargetKey is not null
				? string.Equals(KeyToString(pair.Key), dictionary.TargetKey, StringComparison.Ordinal)
				: dictionary.Index == dictionary.Target;
			if (!selected)
			{
				return false;
			}
			if (dictionary.TargetKey is not null)
			{
				// A key selects the entry's value.
				Push(new Frame(FrameKind.Pair, false, selectsValue: true));
				return true;
			}
			if (matched == path.Count)
			{
				StartCapture();
				return EnterPairOutput(false);
			}
			return EnterPairNavigation();
		}
		if (dictionary.Index >= maxArrayItems || OverBudget)
		{
			return false;
		}
		dictionary.Written++;
		return EnterPairOutput(dictionary.StringKeys);
	}

	/// <inheritdoc/>
	public override void DivideDictionaryPair<TKey, TValue>(KeyValuePair<TKey, TValue> pair)
	{
		DividePairCore();
	}

	/// <inheritdoc/>
	public override void ExitDictionaryPair<TKey, TValue>(KeyValuePair<TKey, TValue> pair)
	{
		ExitPairCore();
	}

	/// <inheritdoc/>
	public override bool EnterPair<TKey, TValue>(KeyValuePair<TKey, TValue> pair)
	{
		if (done)
		{
			return false;
		}
		if (!capturing)
		{
			if (stack.Count == 0 || !NavigationSelectsValue())
			{
				return false;
			}
			if (matched == path.Count)
			{
				StartCapture();
				return EnterPairOutput(false);
			}
			return EnterPairNavigation();
		}
		return BeginValue() && EnterPairOutput(false);
	}

	/// <inheritdoc/>
	public override void DividePair<TKey, TValue>(KeyValuePair<TKey, TValue> pair)
	{
		DividePairCore();
	}

	/// <inheritdoc/>
	public override void ExitPair<TKey, TValue>(KeyValuePair<TKey, TValue> pair)
	{
		ExitPairCore();
	}

	/// <inheritdoc/>
	public override void VisitPrimitive<T>(T value)
	{
		if (done)
		{
			return;
		}
		if (capturing && pendingKey)
		{
			pendingKey = false;
			writer.WritePropertyName(McpText.Truncate(KeyToString(value), maxStringChars));
			return;
		}
		if (!capturing)
		{
			if (stack.Count == 0 || !NavigationSelectsValue())
			{
				return;
			}
			if (matched == path.Count)
			{
				StartCapture();
				WritePrimitive(value);
				CheckCaptureEnd();
				return;
			}
			Miss($"'{DescribeMatched()}' is a {typeof(T).Name} value.");
			return;
		}
		if (BeginValue())
		{
			WritePrimitive(value);
			CheckCaptureEnd();
		}
	}

	/// <inheritdoc/>
	public override void VisitPPtr<TAsset>(PPtr<TAsset> pptr)
	{
		if (done)
		{
			return;
		}
		if (!capturing)
		{
			if (stack.Count == 0 || !NavigationSelectsValue())
			{
				return;
			}
			if (matched == path.Count)
			{
				StartCapture();
				WriteReference(pptr.FileID, pptr.PathID);
				CheckCaptureEnd();
				return;
			}
			Miss($"'{DescribeMatched()}' is a reference; follow it with asset_get on its id.");
			return;
		}
		if (BeginValue())
		{
			WriteReference(pptr.FileID, pptr.PathID);
			CheckCaptureEnd();
		}
	}

	private bool OverBudget => writer.BytesCommitted + writer.BytesPending > maxBytes;

	private bool EnterObjectOutput()
	{
		if (outputDepth >= maxDepth)
		{
			writer.WriteStringValue("{…}");
			DepthCuts++;
			CheckCaptureEnd();
			return false;
		}
		writer.WriteStartObject();
		outputDepth++;
		Push(new Frame(FrameKind.Asset, true));
		return true;
	}

	private bool EnterListOutput<T>(IReadOnlyList<T> list)
	{
		if (list is IReadOnlyList<byte> bytes)
		{
			WriteBytesSummary(bytes as byte[] ?? bytes.ToArray());
			CheckCaptureEnd();
			return false;
		}
		writer.WriteStartArray();
		if (list.Count == 0)
		{
			writer.WriteEndArray();
			CheckCaptureEnd();
			return false;
		}
		if (outputDepth >= maxDepth)
		{
			WriteMoreItem(list.Count);
			writer.WriteEndArray();
			DepthCuts++;
			CheckCaptureEnd();
			return false;
		}
		outputDepth++;
		Push(new Frame(FrameKind.List, true, count: list.Count));
		return true;
	}

	private bool EnterDictionaryOutput(int count, bool stringKeys)
	{
		if (stringKeys)
		{
			writer.WriteStartObject();
		}
		else
		{
			writer.WriteStartArray();
		}
		if (count == 0 || outputDepth >= maxDepth)
		{
			if (count > 0)
			{
				DepthCuts++;
				if (stringKeys)
				{
					writer.WriteNumber("$more", count);
					OmittedItems += count;
				}
				else
				{
					WriteMoreItem(count);
				}
			}
			if (stringKeys)
			{
				writer.WriteEndObject();
			}
			else
			{
				writer.WriteEndArray();
			}
			CheckCaptureEnd();
			return false;
		}
		outputDepth++;
		Push(new Frame(FrameKind.Dictionary, true, count: count, stringKeys: stringKeys));
		return true;
	}

	private bool EnterPairOutput(bool stringKey)
	{
		if (stringKey)
		{
			pendingKey = true;
		}
		else
		{
			writer.WriteStartObject();
			writer.WritePropertyName("Key");
		}
		Push(new Frame(FrameKind.Pair, true, stringKeys: stringKey));
		return true;
	}

	private bool EnterPairNavigation()
	{
		PathSegment segment = path[matched];
		if (segment.IsIndex || segment.Name is not ("Key" or "Value"))
		{
			return Miss($"'{DescribeMatched()}' is a pair; continue the path with Key or Value.");
		}
		matched++;
		Push(new Frame(FrameKind.Pair, false, selectsValue: segment.Name == "Value"));
		return true;
	}

	private void DividePairCore()
	{
		Frame frame = stack[^1];
		frame.InValue = true;
		if (frame.Output && !frame.StringKeys)
		{
			writer.WritePropertyName("Value");
		}
	}

	private void ExitPairCore()
	{
		Frame frame = Pop();
		if (frame.Output)
		{
			if (!frame.StringKeys)
			{
				writer.WriteEndObject();
			}
			CheckCaptureEnd();
		}
		else
		{
			done = true;
		}
	}

	/// <summary>
	/// Decides whether a value inside an output list or dictionary is written, and counts it.
	/// </summary>
	private bool BeginValue()
	{
		if (stack.Count == captureBase)
		{
			return true;
		}
		Frame parent = stack[^1];
		if (parent.Kind is FrameKind.List or FrameKind.Dictionary)
		{
			if (parent.Index >= maxArrayItems || OverBudget)
			{
				return false;
			}
			parent.Written++;
		}
		return true;
	}

	/// <summary>
	/// Decides whether a value reached while following the field path is the selected one.
	/// </summary>
	private bool NavigationSelectsValue()
	{
		Frame parent = stack[^1];
		return parent.Kind switch
		{
			FrameKind.Asset => true,
			FrameKind.List => parent.Index == parent.Target,
			FrameKind.Pair => parent.InValue == parent.SelectsValue,
			_ => false,
		};
	}

	private void StartCapture()
	{
		capturing = true;
		captureBase = stack.Count;
	}

	private void CheckCaptureEnd()
	{
		if (capturing && stack.Count == captureBase)
		{
			capturing = false;
			Found = true;
			done = true;
		}
	}

	private bool Miss(string reason)
	{
		MissReason ??= reason;
		done = true;
		return false;
	}

	private string DescribeMatched()
	{
		return PathSegment.Format(path.Take(matched));
	}

	private void Push(Frame frame) => stack.Add(frame);

	private Frame Pop()
	{
		Frame frame = stack[^1];
		stack.RemoveAt(stack.Count - 1);
		return frame;
	}

	private void WriteMoreItem(int more)
	{
		if (more > 0)
		{
			writer.WriteStartObject();
			writer.WriteNumber("$more", more);
			writer.WriteEndObject();
			OmittedItems += more;
		}
	}

	private void WriteReference(int fileId, long pathId)
	{
		if (fileId == 0 && pathId == 0)
		{
			writer.WriteNullValue();
			return;
		}
		writer.WriteStartObject();
		writer.WriteNumber("fileID", fileId);
		writer.WriteNumber("pathID", pathId);
		if (resolveReference?.Invoke(fileId, pathId) is { } id)
		{
			writer.WriteString("id", id);
		}
		writer.WriteEndObject();
	}

	private void WriteBytesSummary(byte[] bytes)
	{
		writer.WriteStartObject();
		writer.WriteNumber("$bytes", bytes.Length);
		if (bytes.Length > 0)
		{
			if (bytes.Length <= MaxHashedBytes)
			{
				writer.WriteString("sha1", Convert.ToHexStringLower(SHA1.HashData(bytes)));
			}
			writer.WriteString("head", Convert.ToHexStringLower(bytes.AsSpan(0, Math.Min(32, bytes.Length))));
		}
		writer.WriteEndObject();
		SummarizedBytes += bytes.Length;
	}

	private void WritePrimitive<T>(T value)
	{
		switch (value)
		{
			case byte[] bytes:
				WriteBytesSummary(bytes);
				break;
			case string text:
				WriteString(text);
				break;
			case Utf8String utf8:
				WriteString(utf8.String);
				break;
			case bool boolean:
				writer.WriteBooleanValue(boolean);
				break;
			case char character:
				writer.WriteStringValue(character.ToString());
				break;
			case sbyte number:
				writer.WriteNumberValue(number);
				break;
			case byte number:
				writer.WriteNumberValue(number);
				break;
			case short number:
				writer.WriteNumberValue(number);
				break;
			case ushort number:
				writer.WriteNumberValue(number);
				break;
			case int number:
				writer.WriteNumberValue(number);
				break;
			case uint number:
				writer.WriteNumberValue(number);
				break;
			case long number:
				writer.WriteNumberValue(number);
				break;
			case ulong number:
				writer.WriteNumberValue(number);
				break;
			case float number:
				if (float.IsFinite(number))
				{
					writer.WriteNumberValue(number);
				}
				else
				{
					writer.WriteStringValue(number.ToString(CultureInfo.InvariantCulture));
				}
				break;
			case double number:
				if (double.IsFinite(number))
				{
					writer.WriteNumberValue(number);
				}
				else
				{
					writer.WriteStringValue(number.ToString(CultureInfo.InvariantCulture));
				}
				break;
			default:
				WriteString(value?.ToString() ?? "");
				break;
		}
	}

	private void WriteString(string text)
	{
		if (text.Length > maxStringChars)
		{
			CutStrings++;
		}
		writer.WriteStringValue(McpText.Truncate(text, maxStringChars));
	}

	private static string KeyToString<T>(T key)
	{
		return key switch
		{
			string text => text,
			Utf8String utf8 => utf8.String,
			_ => Convert.ToString(key, CultureInfo.InvariantCulture) ?? "",
		};
	}

	private static bool IsString<T>() => typeof(T) == typeof(string) || typeof(T) == typeof(Utf8String);

	private enum FrameKind
	{
		Asset,
		List,
		Dictionary,
		Pair,
	}

	/// <summary>
	/// One open object, list, dictionary or pair, either being written or being searched for the field path.
	/// </summary>
	private sealed class Frame
	{
		public Frame(FrameKind kind, bool output, int count = 0, bool stringKeys = false, int target = -1, string? targetKey = null, bool selectsValue = false)
		{
			Kind = kind;
			Output = output;
			Count = count;
			StringKeys = stringKeys;
			Target = target;
			TargetKey = targetKey;
			SelectsValue = selectsValue;
		}

		public FrameKind Kind { get; }
		public bool Output { get; }
		public int Index { get; set; }
		public int Count { get; }
		public int Written { get; set; }
		public bool StringKeys { get; }
		public int Target { get; }
		public string? TargetKey { get; }
		public bool InValue { get; set; }
		public bool SelectsValue { get; }
		public bool FieldMatched { get; set; }
	}
}

/// <summary>
/// One segment of a field path: a field name, a dictionary key or an index.
/// </summary>
internal readonly record struct PathSegment(string Name, int Index)
{
	/// <summary>
	/// True if this segment is an index in brackets.
	/// </summary>
	public bool IsIndex => Index >= 0;

	/// <inheritdoc/>
	public override string ToString() => IsIndex ? string.Create(CultureInfo.InvariantCulture, $"[{Index}]") : Name;

	/// <summary>
	/// Parses a path such as <c>m_Materials[0]</c> or <c>m_SavedProperties.m_Colors</c>.
	/// </summary>
	/// <exception cref="McpToolException">The path is malformed.</exception>
	public static List<PathSegment> Parse(string text)
	{
		List<PathSegment> segments = [];
		int i = 0;
		while (i < text.Length)
		{
			if (text[i] == '.')
			{
				i++;
				continue;
			}
			if (text[i] == '[')
			{
				int close = text.IndexOf(']', i);
				if (close < 0 || !int.TryParse(text.AsSpan(i + 1, close - i - 1), NumberStyles.None, CultureInfo.InvariantCulture, out int index))
				{
					throw McpToolException.Invalid($"'{text}' is not a valid field path.", "Use names and [index], e.g. m_Materials[0] or m_SavedProperties.m_Colors.");
				}
				segments.Add(new PathSegment("", index));
				i = close + 1;
				continue;
			}
			int end = text.IndexOfAny(['.', '['], i);
			if (end < 0)
			{
				end = text.Length;
			}
			segments.Add(new PathSegment(text[i..end], -1));
			i = end;
		}
		if (segments.Count == 0)
		{
			throw McpToolException.Invalid("The field path is empty.");
		}
		return segments;
	}

	/// <summary>
	/// Formats segments back into a path.
	/// </summary>
	public static string Format(IEnumerable<PathSegment> segments)
	{
		System.Text.StringBuilder builder = new();
		foreach (PathSegment segment in segments)
		{
			if (!segment.IsIndex && builder.Length > 0)
			{
				builder.Append('.');
			}
			builder.Append(segment.ToString());
		}
		return builder.ToString();
	}
}
