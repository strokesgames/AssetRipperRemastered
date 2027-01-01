using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Import.Structure.Assembly.Managers;
using System.Text;

namespace AssetRipper.Processing.Assemblies;

/// <summary>
/// Looks for names in the brackets of the attributes of assemblies that were read from files, without reading the attributes.
/// </summary>
/// <remarks>
/// AsmResolver reads the arguments of an attribute, the body of a method and most other things the first time that somebody asks for
/// them, and writes what was read in another way than what was not. A search through everything therefore changes the bytes of every
/// assembly, also if nothing is found. The file stores the name of a property that an attribute sets as text with its length in front,
/// so the stored bytes of the attributes and the names of their types answer whether a name can be there at all.
/// </remarks>
internal static class AttributeNameSearch
{
	/// <summary>
	/// Whether an attribute of the loaded assemblies may set a property or a field with one of the names.
	/// </summary>
	/// <param name="manager">The loaded assemblies. Their names have to be the ones of their files.</param>
	/// <param name="names">The names of the properties and fields.</param>
	/// <param name="typeNames">The names of the attribute types that have them, without namespaces.</param>
	/// <returns>False only if no attribute does. True can be wrong, because other texts of an attribute look the same.</returns>
	public static bool MayBeSet(IAssemblyManager manager, IReadOnlySet<string> names, IReadOnlySet<string> typeNames)
	{
		List<byte[]> texts = [.. names.Select(Encode)];
		return texts.Count > 0 && manager.GetAllModules().Any(module => MayBeSet(module, texts, names, typeNames));
	}

	private static bool MayBeSet(ModuleDefinition module, List<byte[]> texts, IReadOnlySet<string> names, IReadOnlySet<string> typeNames)
	{
		if (module.DotNetDirectory?.Metadata is not { } metadata
			|| !metadata.TryGetStream(out TablesStream? tables)
			|| !metadata.TryGetStream(out BlobStream? blobs)
			|| !metadata.TryGetStream(out StringsStream? strings))
		{
			// A module that was made in memory has nothing that could be read later.
			return GetOwners(module).SelectMany(owner => owner.CustomAttributes).Any(attribute => IsSet(attribute, names));
		}

		MetadataTable<CustomAttributeRow> attributes = tables.GetTable<CustomAttributeRow>();
		if (attributes.Count > 0 && tables.Name != "#~")
		{
			// Tables that are not in the usual form can have their rows in another order.
			return true;
		}
		HashSet<uint> seen = [];
		foreach (CustomAttributeRow row in attributes)
		{
			if (seen.Add(row.Value)
				&& blobs.GetBlobByIndex(row.Value) is { } blob
				&& texts.Any(text => blob.AsSpan().IndexOf(text) >= 0))
			{
				// Equal arguments are stored once for all attributes, so the type of this one says nothing about the others.
				seen.Remove(row.Value);
				if (GetTypeName(row, tables, strings) is not { } typeName || typeNames.Contains(typeName))
				{
					return true;
				}
			}
		}
		return false;
	}

	/// <summary>
	/// The name of the type of an attribute, or null if the tables do not say it in a simple way.
	/// </summary>
	private static string? GetTypeName(CustomAttributeRow row, TablesStream tables, StringsStream strings)
	{
		MetadataTable<TypeDefinitionRow> types = tables.GetTable<TypeDefinitionRow>();
		MetadataToken constructor = tables.GetIndexEncoder(CodedIndex.CustomAttributeType).DecodeIndex(row.Type);
		MetadataToken type;
		if (constructor.Table is TableIndex.MemberRef && tables.GetTable<MemberReferenceRow>().TryGetByRid(constructor.Rid, out MemberReferenceRow reference))
		{
			type = tables.GetIndexEncoder(CodedIndex.MemberRefParent).DecodeIndex(reference.Parent);
		}
		else if (constructor.Table is TableIndex.Method)
		{
			// A type has the methods from its first one to the first one of the next type.
			uint owner = 0;
			for (uint rid = 1; rid <= types.Count && types.GetByRid(rid).MethodList <= constructor.Rid; rid++)
			{
				owner = rid;
			}
			type = new MetadataToken(TableIndex.TypeDef, owner);
		}
		else
		{
			return null;
		}

		return type.Table switch
		{
			TableIndex.TypeRef when tables.GetTable<TypeReferenceRow>().TryGetByRid(type.Rid, out TypeReferenceRow typeReference) => strings.GetStringByIndex(typeReference.Name)?.Value,
			TableIndex.TypeDef when types.TryGetByRid(type.Rid, out TypeDefinitionRow typeDefinition) => strings.GetStringByIndex(typeDefinition.Name)?.Value,
			_ => null,
		};
	}

	private static bool IsSet(CustomAttribute attribute, IReadOnlySet<string> names)
	{
		// An attribute that cannot be read is one that nobody can be sure about.
		return AttributeMembers.TryRead(attribute) is not { } signature
			|| signature.NamedArguments.Any(argument => argument.MemberName?.Value is { } name && names.Contains(name));
	}

	private static IEnumerable<IHasCustomAttribute> GetOwners(ModuleDefinition module)
	{
		List<IHasCustomAttribute> owners = [module, .. module.ExportedTypes];
		if (module.Assembly is { } assembly)
		{
			owners.Add(assembly);
		}
		foreach (TypeDefinition type in module.GetAllTypes())
		{
			owners.Add(type);
			owners.AddRange(type.GenericParameters);
			owners.AddRange(type.GenericParameters.SelectMany(parameter => parameter.Constraints));
			owners.AddRange(type.Interfaces);
			owners.AddRange(type.Fields);
			owners.AddRange(type.Properties);
			owners.AddRange(type.Events);
			foreach (MethodDefinition method in type.Methods)
			{
				owners.Add(method);
				owners.AddRange(method.ParameterDefinitions);
				owners.AddRange(method.GenericParameters);
				owners.AddRange(method.GenericParameters.SelectMany(parameter => parameter.Constraints));
			}
		}
		return owners;
	}

	/// <summary>
	/// The text as an attribute stores it: the length as a compressed number and then UTF-8.
	/// </summary>
	private static byte[] Encode(string name)
	{
		byte[] text = Encoding.UTF8.GetBytes(name);
		byte[] length = text.Length switch
		{
			< 0x80 => [(byte)text.Length],
			< 0x4000 => [(byte)(0x80 | (text.Length >> 8)), (byte)(text.Length & 0xFF)],
			_ => [(byte)(0xC0 | (text.Length >> 24)), (byte)((text.Length >> 16) & 0xFF), (byte)((text.Length >> 8) & 0xFF), (byte)(text.Length & 0xFF)],
		};
		return [.. length, .. text];
	}
}
