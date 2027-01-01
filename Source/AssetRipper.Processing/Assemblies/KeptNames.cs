using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Assets;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.IO.Endian;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_74;
using AssetRipper.SourceGenerated.Subclasses.AnimationEvent;
using System.Buffers.Binary;
using System.Text;

namespace AssetRipper.Processing.Assemblies;

/// <summary>
/// The names of members that the game also has as text, so that nobody knows if the text means the member.
/// </summary>
/// <remarks>
/// Unity finds the methods of a <c>UnityEvent</c>, of an animation event, of <c>Invoke("Open", 1)</c>, <c>StartCoroutine</c> and
/// <c>SendMessage</c> by name, and a game can do the same with reflection. Such a member must keep its name.
/// </remarks>
internal sealed class KeptNames
{
	private readonly HashSet<string> kept = new(StringComparer.Ordinal);
	private readonly HashSet<string> candidates;
	private readonly int longestName;

	private KeptNames(HashSet<string> candidates)
	{
		this.candidates = candidates;
		longestName = candidates.Count == 0 ? 0 : candidates.Max(name => Encoding.UTF8.GetByteCount(name));
	}

	/// <summary>
	/// Finds out which of some names are also a text in the code or in the assets of a game.
	/// </summary>
	/// <remarks>
	/// The data of the components is searched as it is, without the types that it belongs to. Reading it as fields would fix the names of
	/// the fields too early, and would miss the components whose types are not known.
	/// </remarks>
	public static KeptNames Find(GameData gameData, HashSet<string> candidates)
	{
		KeptNames result = new(candidates);
		if (candidates.Count > 0)
		{
			result.AddCode(gameData.AssemblyManager);
			foreach (IUnityObjectBase asset in gameData.GameBundle.FetchAssets())
			{
				result.AddAsset(asset);
			}
		}
		return result;
	}

	/// <summary>
	/// Whether a member with this name has to keep it.
	/// </summary>
	public bool Contains(string? name)
	{
		return name is not null && kept.Contains(name);
	}

	private void AddCode(IAssemblyManager manager)
	{
		manager.ForEachAssembly(AddAttributes);
		manager.ForEachType(type =>
		{
			AddAttributes(type);
			foreach (FieldDefinition field in type.Fields)
			{
				AddAttributes(field);
				if (field.Constant is { Type: ElementType.String, Value.Data: { } data })
				{
					Add(Encoding.Unicode.GetString(data));
				}
			}
			foreach (PropertyDefinition property in type.Properties)
			{
				AddAttributes(property);
			}
			foreach (EventDefinition @event in type.Events)
			{
				AddAttributes(@event);
			}
		});
		manager.ForEachMethod(method =>
		{
			AddAttributes(method);
			foreach (ParameterDefinition parameter in method.ParameterDefinitions)
			{
				AddAttributes(parameter);
			}
			if (method.CilMethodBody is not { } body)
			{
				return;
			}
			foreach (CilInstruction instruction in body.Instructions)
			{
				if (instruction.Operand is string text)
				{
					Add(text);
				}
			}
		});
	}

	private void AddAttributes(IHasCustomAttribute owner)
	{
		if (!owner.HasCustomAttributes)
		{
			return;
		}
		foreach (CustomAttribute attribute in owner.CustomAttributes)
		{
			// The name of the indexers follows them.
			if (!attribute.IsType("System.Reflection", "DefaultMemberAttribute") && AttributeMembers.TryRead(attribute) is { } signature)
			{
				foreach (CustomAttributeArgument argument in signature.FixedArguments.Concat(signature.NamedArguments.Select(a => a.Argument)))
				{
					foreach (object? element in argument.Elements)
					{
						AddElement(element);
					}
				}
			}
		}
	}

	private void AddElement(object? element)
	{
		switch (element)
		{
			case string text:
				Add(text);
				break;
			case AsmResolver.Utf8String text:
				Add(text.Value);
				break;
			case BoxedArgument boxed:
				AddElement(boxed.Value);
				break;
			case IEnumerable<object?> array:
				foreach (object? item in array)
				{
					AddElement(item);
				}
				break;
		}
	}

	private void AddAsset(IUnityObjectBase asset)
	{
		switch (asset)
		{
			case IMonoBehaviour { Structure: UnloadedStructure structure } behaviour:
				AddData(structure.StructureData, behaviour.Collection.EndianType);
				break;
			case IMonoBehaviour { Structure: SerializableStructure structure }:
				AddStructure(structure);
				break;
			case IAnimationClip clip:
				foreach (IAnimationEvent animationEvent in clip.Events_C74)
				{
					Add(animationEvent.FunctionName.String);
				}
				break;
		}
	}

	/// <summary>
	/// Finds the names in the data of a component, where the length of a text comes before it.
	/// </summary>
	private void AddData(ReadOnlySpan<byte> data, EndianType endian)
	{
		HashSet<string>.AlternateLookup<ReadOnlySpan<char>> lookup = candidates.GetAlternateLookup<ReadOnlySpan<char>>();
		Span<char> characters = new char[longestName];
		for (int i = 0; i + sizeof(int) < data.Length; i++)
		{
			ReadOnlySpan<byte> rest = data[i..];
			int length = endian is EndianType.LittleEndian ? BinaryPrimitives.ReadInt32LittleEndian(rest) : BinaryPrimitives.ReadInt32BigEndian(rest);
			if (length > 0 && length <= longestName && length <= rest.Length - sizeof(int))
			{
				int count = Encoding.UTF8.GetChars(rest.Slice(sizeof(int), length), characters);
				if (lookup.TryGetValue(characters[..count], out string? name))
				{
					kept.Add(name);
				}
			}
		}
	}

	private void AddStructure(SerializableStructure structure)
	{
		foreach (SerializableValue field in structure.Fields)
		{
			AddValue(field.CValue);
		}
	}

	private void AddValue(object? value)
	{
		switch (value)
		{
			case Utf8String text:
				Add(text.String);
				break;
			case SerializableStructure structure:
				AddStructure(structure);
				break;
			case SerializablePair pair:
				AddValue(pair.First.CValue);
				AddValue(pair.Second.CValue);
				break;
			case object?[] array:
				foreach (object? item in array)
				{
					AddValue(item);
				}
				break;
		}
	}

	private void Add(string text)
	{
		if (candidates.Contains(text))
		{
			kept.Add(text);
		}
	}
}
