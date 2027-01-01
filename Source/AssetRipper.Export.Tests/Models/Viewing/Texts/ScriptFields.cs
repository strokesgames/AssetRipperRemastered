using AssetRipper.Assets;
using AssetRipper.Assets.Collections;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.Primitives;
using AssetRipper.SerializationLogic;
using AssetRipper.SourceGenerated.Classes.ClassID_0;
using AssetRipper.SourceGenerated.Subclasses.PPtr_Object;
using System.Collections;
using System.Numerics;
using PrimitiveType = AssetRipper.SerializationLogic.PrimitiveType;

namespace AssetRipper.Export.Tests.Models.Viewing.Texts;

/// <summary>
/// The fields of a script with the values that a test gives them: numbers, texts, colors, assets, other fields, and lists of these.
/// </summary>
internal sealed class ScriptFields : IEnumerable
{
	private readonly List<(string Name, object? Value)> fields = [];

	public void Add(string name, object? value)
	{
		fields.Add((name, value));
	}

	IEnumerator IEnumerable.GetEnumerator()
	{
		return fields.GetEnumerator();
	}

	/// <summary>
	/// Makes a copy with other values for some of the fields, and with new fields behind them.
	/// </summary>
	public ScriptFields Replace(ScriptFields others)
	{
		ScriptFields result = [];
		foreach ((string name, object? value) in fields.Where(field => !others.fields.Any(other => other.Name == field.Name)).Concat(others.fields))
		{
			result.Add(name, value);
		}
		return result;
	}

	/// <summary>
	/// Makes the fields as the program has them after it has read a file.
	/// </summary>
	/// <param name="collection">The file, for the pointers.</param>
	public SerializableStructure Create(AssetCollection collection)
	{
		SerializableStructure structure = new FieldsType(fields.Select(field => new SerializableType.Field(GetType(field.Value), field.Value is Array ? 1 : 0, field.Name, false))).CreateSerializableStructure();
		structure.InitializeFields(collection.Version);
		for (int i = 0; i < fields.Count; i++)
		{
			Set(ref structure.Fields[i], fields[i].Value, collection);
		}
		return structure;
	}

	private static void Set(ref SerializableValue field, object? value, AssetCollection collection)
	{
		switch (value)
		{
			case int number:
				field.AsInt32 = number;
				break;
			case bool flag:
				field.AsBoolean = flag;
				break;
			case float number:
				field.AsSingle = number;
				break;
			case string text:
				field.AsString = text;
				break;
			case int[] numbers:
				field.AsInt32Array = numbers;
				break;
			case Vector4 vector:
				field.AsAsset = CreateVector(vector).Create(collection);
				break;
			case Array items:
				field.AsAssetArray = items.Cast<object?>().Select(item => item is ScriptFields part ? part.Create(collection) : CreatePointer(item as IUnityObjectBase, collection)).ToArray();
				break;
			case ScriptFields part:
				field.AsAsset = part.Create(collection);
				break;
			default:
				field.AsAsset = CreatePointer(value as IUnityObjectBase, collection);
				break;
		}
	}

	/// <summary>
	/// A color and a margin have other names for the same four numbers.
	/// </summary>
	private static ScriptFields CreateVector(Vector4 vector)
	{
		return new()
		{
			{ "r", vector.X },
			{ "g", vector.Y },
			{ "b", vector.Z },
			{ "a", vector.W },
			{ "x", vector.X },
			{ "y", vector.Y },
			{ "z", vector.Z },
			{ "w", vector.W },
		};
	}

	private static IUnityAssetBase CreatePointer(IUnityObjectBase? asset, AssetCollection collection)
	{
		IUnityAssetBase pointer = SerializablePointerType.Shared.CreateInstance(1, collection.Version);
		((IPPtr_Object)pointer).SetAsset(collection, asset as IObject);
		return pointer;
	}

	private static SerializableType GetType(object? value)
	{
		return value switch
		{
			int or int[] => new ValueType(PrimitiveType.Int),
			bool => new ValueType(PrimitiveType.Bool),
			float => new ValueType(PrimitiveType.Single),
			string => new ValueType(PrimitiveType.String),
			Vector4 or ScriptFields or ScriptFields[] => new FieldsType([]),
			_ => SerializablePointerType.Shared,
		};
	}

	private sealed class FieldsType : SerializableType
	{
		public FieldsType(IEnumerable<Field> fields) : base("Game", PrimitiveType.Complex, "Fields")
		{
			Fields = fields.ToArray();
			MaxDepth = 1;
		}
	}

	private sealed class ValueType : SerializableType
	{
		public ValueType(PrimitiveType type) : base(null, type, type.ToString())
		{
			MaxDepth = 0;
		}
	}
}
