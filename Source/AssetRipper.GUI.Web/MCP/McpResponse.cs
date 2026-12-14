using ModelContextProtocol.Protocol;
using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Math = System.Math;

namespace AssetRipper.GUI.Web.MCP;

/// <summary>
/// Writes one compact JSON tool result and keeps track of its size against a byte budget.
/// </summary>
/// <remarks>
/// Tools write their result directly with <see cref="Json"/>. List items are first written into their own buffer with
/// <see cref="Build(Action{Utf8JsonWriter})"/>, so a tool can check <see cref="Fits(int)"/> before adding an item and stop
/// with a truncation marker instead of exceeding the budget.
/// </remarks>
internal sealed class McpResponse
{
	/// <summary>
	/// The default response budget in bytes.
	/// </summary>
	public const int DefaultMaxBytes = 8192;

	/// <summary>
	/// The largest response budget a caller can ask for.
	/// </summary>
	public const int MaxMaxBytes = 32768;

	/// <summary>
	/// The smallest response budget, so error details and truncation markers always fit.
	/// </summary>
	public const int MinMaxBytes = 1024;

	/// <summary>
	/// Bytes kept free for closing brackets and the trailing paging fields.
	/// </summary>
	public const int Reserve = 200;

	private static readonly JsonWriterOptions WriterOptions = CreateWriterOptions();

	private readonly ArrayBufferWriter<byte> buffer = new(1024);

	/// <summary>
	/// Creates a response with the given budget, clamped to the allowed range.
	/// </summary>
	public McpResponse(int? maxBytes = null)
	{
		MaxBytes = ClampBudget(maxBytes);
		Json = new Utf8JsonWriter(buffer, WriterOptions);
	}

	/// <summary>
	/// The writer for the response.
	/// </summary>
	public Utf8JsonWriter Json { get; }

	/// <summary>
	/// The byte budget of the response.
	/// </summary>
	public int MaxBytes { get; }

	/// <summary>
	/// The number of bytes written so far.
	/// </summary>
	public long Length => Json.BytesCommitted + Json.BytesPending;

	/// <summary>
	/// The bytes left before the budget, after the <see cref="Reserve"/>.
	/// </summary>
	public int Remaining => (int)Math.Max(0, MaxBytes - Reserve - Length);

	/// <summary>
	/// True if <paramref name="additional"/> more bytes fit in the budget, keeping the <see cref="Reserve"/>.
	/// </summary>
	public bool Fits(int additional) => Length + additional + Reserve <= MaxBytes;

	/// <summary>
	/// Clamps a requested budget to the allowed range.
	/// </summary>
	public static int ClampBudget(int? maxBytes)
	{
		return Math.Clamp(maxBytes ?? DefaultMaxBytes, MinMaxBytes, MaxMaxBytes);
	}

	/// <summary>
	/// Writes a JSON value into its own buffer, for size checks before it is added with <see cref="WriteRaw(byte[])"/>.
	/// </summary>
	public static byte[] Build(Action<Utf8JsonWriter> write)
	{
		ArrayBufferWriter<byte> itemBuffer = new(256);
		using (Utf8JsonWriter writer = new(itemBuffer, WriterOptions))
		{
			write(writer);
		}
		return itemBuffer.WrittenSpan.ToArray();
	}

	/// <summary>
	/// Adds a value written by <see cref="Build(Action{Utf8JsonWriter})"/>.
	/// </summary>
	public void WriteRaw(byte[] value)
	{
		Json.WriteRawValue(value, skipInputValidation: true);
	}

	/// <summary>
	/// Finishes the response and returns it as a tool result with one text block.
	/// </summary>
	public CallToolResult ToResult()
	{
		Json.Flush();
		return McpResults.Text(Encoding.UTF8.GetString(buffer.WrittenSpan));
	}

	/// <summary>
	/// Finishes the response and returns its text.
	/// </summary>
	public string ToText()
	{
		Json.Flush();
		return Encoding.UTF8.GetString(buffer.WrittenSpan);
	}

	/// <summary>
	/// The writer options every MCP JSON writer uses: compact, without escaping non-ASCII text.
	/// </summary>
	public static JsonWriterOptions Options => WriterOptions;

	private static JsonWriterOptions CreateWriterOptions()
	{
		JsonWriterOptions options = new();
		options.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
		options.Indented = false;
		return options;
	}
}
