using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Metadata;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.SerializationLogic;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.ColorRGBAf;
using AssetRipper.SourceGenerated.Subclasses.Vector4f;
using System.Numerics;
using System.Runtime.CompilerServices;
using PrimitiveType = AssetRipper.SerializationLogic.PrimitiveType;

namespace AssetRipper.Export.Modules.Models.Viewing.Texts;

/// <summary>
/// The fields of a script by their names.
/// </summary>
/// <remarks>
/// Each version of TextMesh Pro has other fields, so every one can be missing and gets a default then. The files are not trusted, so
/// a number is always finite. Reading changes nothing in the game: the fields are a copy when nobody has loaded them yet.
/// </remarks>
internal readonly struct TextFields
{
	/// <summary>
	/// With fewer fields than this, looking at all of them is faster than anything else.
	/// </summary>
	private const int ManyFields = 16;

	/// <summary>
	/// The numbers of the fields for each kind of script. A text has more than 80 fields, and a scene can have thousands of texts.
	/// </summary>
	private static readonly ConditionalWeakTable<SerializableType, Dictionary<string, int>> FieldNumbers = new();

	private readonly SerializableStructure structure;
	private readonly AssetCollection collection;

	/// <param name="structure">The fields.</param>
	/// <param name="collection">The file that they are in, for the pointers.</param>
	public TextFields(SerializableStructure structure, AssetCollection collection)
	{
		this.structure = structure;
		this.collection = collection;
	}

	/// <summary>
	/// Reads the fields of a script.
	/// </summary>
	/// <returns>Null when they cannot be read, for example because the scripts of the game are not loaded.</returns>
	public static TextFields? TryRead(IMonoBehaviour behaviour)
	{
		SerializableStructure? fields = behaviour.Structure switch
		{
			UnloadedStructure unloaded => unloaded.ReadCopy(out _),
			SerializableStructure loaded => loaded,
			_ => null,
		};
		return fields is null ? null : new TextFields(fields, behaviour.Collection);
	}

	/// <summary>
	/// Whether there is a field with this name.
	/// </summary>
	public bool Has(string name)
	{
		return TryGetIndex(name, out _);
	}

	/// <summary>
	/// Gets a number. A broken one counts as missing.
	/// </summary>
	public float GetNumber(string name, float defaultValue = 0)
	{
		return TryGetIndex(name, out int index) ? GetNumber(structure, index, defaultValue) : defaultValue;
	}

	/// <summary>
	/// Gets a whole number.
	/// </summary>
	public int GetInteger(string name, int defaultValue = 0)
	{
		return !TryGetIndex(name, out int index)
			? defaultValue
			: structure.Type.Fields[index].Type.Type is PrimitiveType.Single or PrimitiveType.Double
				? ShaderState.ToInt32(GetNumber(structure, index, defaultValue))
				: structure.Fields[index].AsInt32;
	}

	/// <summary>
	/// Gets a switch. Some files store it as a number.
	/// </summary>
	public bool GetFlag(string name, bool defaultValue = false)
	{
		return TryGetValue(name, out SerializableValue value) ? value.AsInt32 != 0 : defaultValue;
	}

	/// <summary>
	/// Gets a text.
	/// </summary>
	public string GetText(string name)
	{
		return TryGetValue(name, out SerializableValue value) ? value.AsString.String : "";
	}

	/// <summary>
	/// Gets the numbers of a list.
	/// </summary>
	public IReadOnlyList<int> GetIntegers(string name)
	{
		return TryGetValue(name, out SerializableValue value)
			? value.CValue switch
			{
				int[] numbers => numbers,
				uint[] numbers => Array.ConvertAll(numbers, static number => unchecked((int)number)),
				_ => [],
			}
			: [];
	}

	/// <summary>
	/// Gets a color.
	/// </summary>
	public Vector4 GetColor(string name, Vector4 defaultValue)
	{
		return TryGetValue(name, out SerializableValue value)
			? value.CValue switch
			{
				IColorRGBAf color => Finite(new Vector4(color.R, color.G, color.B, color.A)),
				SerializableStructure fields => GetVector(fields, "r", "g", "b", "a"),
				_ => defaultValue,
			}
			: defaultValue;
	}

	/// <summary>
	/// Gets four numbers.
	/// </summary>
	public Vector4 GetVector(string name)
	{
		return TryGetValue(name, out SerializableValue value)
			? value.CValue switch
			{
				IVector4f vector => Finite(new Vector4(vector.X, vector.Y, vector.Z, vector.W)),
				SerializableStructure fields => GetVector(fields, "x", "y", "z", "w"),
				_ => default,
			}
			: default;
	}

	/// <summary>
	/// Gets the fields inside a field.
	/// </summary>
	public TextFields? GetFields(string name)
	{
		return TryGetValue(name, out SerializableValue value) && value.CValue is SerializableStructure fields ? new TextFields(fields, collection) : null;
	}

	/// <summary>
	/// Gets the items of a list that have fields.
	/// </summary>
	public IEnumerable<TextFields> GetList(string name)
	{
		AssetCollection file = collection;
		return TryGetValue(name, out SerializableValue value)
			? value.AsAssetArray.OfType<SerializableStructure>().Select(item => new TextFields(item, file))
			: [];
	}

	/// <summary>
	/// Gets the asset that a pointer names.
	/// </summary>
	/// <returns>Null when there is none, or when it is not in the loaded files or something else.</returns>
	public T? GetAsset<T>(string name) where T : class, IUnityObjectBase
	{
		return TryGetValue(name, out SerializableValue value) ? GetAsset<T>(collection, value.AsPPtr) : null;
	}

	/// <summary>
	/// Whether a pointer names an asset, also one that is not in the loaded files.
	/// </summary>
	public bool HasPointer(string name)
	{
		return TryGetValue(name, out SerializableValue value) && value.AsPPtr.PathID != 0;
	}

	/// <summary>
	/// Gets the assets of a list of pointers, with null for each one that is not there.
	/// </summary>
	public IReadOnlyList<T?> GetAssets<T>(string name) where T : class, IUnityObjectBase
	{
		AssetCollection file = collection;
		return TryGetValue(name, out SerializableValue value) ? value.AsAssetArray.Select(item => item is IPPtr pointer ? GetAsset<T>(file, pointer) : null).ToArray() : [];
	}

	/// <summary>
	/// Gets the assets of a list of pointers without the empty ones, and with null for each one that is not in the loaded files.
	/// </summary>
	public IReadOnlyList<T?> GetNamedAssets<T>(string name) where T : class, IUnityObjectBase
	{
		AssetCollection file = collection;
		return TryGetValue(name, out SerializableValue value)
			? value.AsAssetArray.OfType<IPPtr>().Where(static pointer => pointer.PathID != 0).Select(pointer => GetAsset<T>(file, pointer)).ToArray()
			: [];
	}

	private bool TryGetIndex(string name, out int index)
	{
		return structure.Fields.Length < ManyFields
			? structure.TryGetIndex(name, out index)
			: FieldNumbers.GetValue(structure.Type, CountFields).TryGetValue(name, out index);
	}

	private bool TryGetValue(string name, out SerializableValue value)
	{
		bool isThere = TryGetIndex(name, out int index);
		value = isThere ? structure.Fields[index] : default;
		return isThere;
	}

	private static Dictionary<string, int> CountFields(SerializableType type)
	{
		Dictionary<string, int> result = new(StringComparer.Ordinal);
		for (int i = 0; i < type.Fields.Count; i++)
		{
			result.TryAdd(type.Fields[i].Name, i);
		}
		return result;
	}

	private static T? GetAsset<T>(AssetCollection collection, IPPtr pointer) where T : class, IUnityObjectBase
	{
		return pointer.PathID != 0 ? collection.TryGetAsset(pointer.FileID, pointer.PathID) as T : null;
	}

	/// <remarks>
	/// The same field can be a whole number in one version and have a fraction in the next one, like the size of a font.
	/// </remarks>
	private static float GetNumber(SerializableStructure fields, int index, float defaultValue)
	{
		SerializableValue value = fields.Fields[index];
		float number = fields.Type.Fields[index].Type.Type switch
		{
			PrimitiveType.Single => value.AsSingle,
			PrimitiveType.Double => (float)value.AsDouble,
			_ => value.AsInt32,
		};
		return float.IsFinite(number) ? number : defaultValue;
	}

	private static Vector4 GetVector(SerializableStructure fields, string x, string y, string z, string w)
	{
		return new Vector4(GetPart(x), GetPart(y), GetPart(z), GetPart(w));

		float GetPart(string name)
		{
			return fields.TryGetIndex(name, out int index) ? GetNumber(fields, index, 0) : 0;
		}
	}

	private static Vector4 Finite(Vector4 value)
	{
		return new Vector4(ViewerFormat.Finite(value.X), ViewerFormat.Finite(value.Y), ViewerFormat.Finite(value.Z), ViewerFormat.Finite(value.W));
	}
}
