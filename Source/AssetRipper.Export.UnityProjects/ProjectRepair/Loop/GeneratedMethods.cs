using ICSharpCode.Decompiler.Disassembler;
using ICSharpCode.Decompiler.Metadata;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

/// <summary>
/// Finds the methods that the compiler made for the code of other methods: lambda expressions, local functions, iterators.
/// </summary>
/// <remarks>
/// They have no source of their own. When the body of a method goes, they go with it, and that is no additional loss.
/// </remarks>
internal static class GeneratedMethods
{
	private const byte GenericInstance = 0x15;

	/// <summary>
	/// Adds the generated methods that belong to some methods.
	/// </summary>
	/// <param name="library">The library of the game.</param>
	/// <param name="methods">The metadata tokens of the methods.</param>
	/// <returns>The methods themselves and everything that was made for them.</returns>
	public static IReadOnlySet<int> AddTo(MetadataFile library, IEnumerable<int> methods)
	{
		HashSet<int> found = [];
		Stack<MethodDefinitionHandle> pending = new();
		foreach (int token in methods)
		{
			if (MetadataTokens.EntityHandle(token) is { Kind: HandleKind.MethodDefinition } handle && found.Add(token))
			{
				pending.Push((MethodDefinitionHandle)handle);
			}
		}
		while (pending.TryPop(out MethodDefinitionHandle method))
		{
			foreach (MethodDefinitionHandle used in FindUsed(library, method))
			{
				if (found.Add(MetadataTokens.GetToken(used)))
				{
					pending.Push(used);
				}
			}
		}
		return found;
	}

	private static IEnumerable<MethodDefinitionHandle> FindUsed(MetadataFile library, MethodDefinitionHandle method)
	{
		MetadataReader metadata = library.Metadata;
		foreach (EntityHandle operand in ReadOperands(library, method))
		{
			switch (operand.Kind)
			{
				case HandleKind.MethodDefinition:
					MethodDefinitionHandle target = (MethodDefinitionHandle)operand;
					TypeDefinitionHandle owner = metadata.GetMethodDefinition(target).GetDeclaringType();
					if (IsGenerated(metadata, metadata.GetMethodDefinition(target).Name))
					{
						yield return target;
					}
					foreach (MethodDefinitionHandle member in GetMethodsOfOneUser(metadata, owner))
					{
						yield return member;
					}
					break;
				case HandleKind.FieldDefinition:
					foreach (MethodDefinitionHandle member in GetMethodsOfOneUser(metadata, metadata.GetFieldDefinition((FieldDefinitionHandle)operand).GetDeclaringType()))
					{
						yield return member;
					}
					break;
				case HandleKind.TypeDefinition:
					foreach (MethodDefinitionHandle member in GetMethodsOfOneUser(metadata, (TypeDefinitionHandle)operand))
					{
						yield return member;
					}
					break;
				case HandleKind.MemberReference:
					MemberReference reference = metadata.GetMemberReference((MemberReferenceHandle)operand);
					TypeDefinitionHandle type = reference.Parent.Kind switch
					{
						HandleKind.TypeSpecification => FindGenericType(metadata, (TypeSpecificationHandle)reference.Parent),
						HandleKind.TypeDefinition => (TypeDefinitionHandle)reference.Parent,
						_ => default,
					};
					if (type.IsNil)
					{
						break;
					}
					string name = metadata.GetString(reference.Name);
					foreach (MethodDefinitionHandle member in metadata.GetTypeDefinition(type).GetMethods())
					{
						if (IsGenerated(metadata, reference.Name) && metadata.GetString(metadata.GetMethodDefinition(member).Name) == name)
						{
							yield return member;
						}
					}
					foreach (MethodDefinitionHandle member in GetMethodsOfOneUser(metadata, type))
					{
						yield return member;
					}
					break;
			}
		}
	}

	/// <summary>
	/// The methods of a class that the compiler made for one method: an iterator, or the variables that lambda expressions share.
	/// </summary>
	/// <remarks>
	/// All other lambda expressions of a type are together in the class <c>&lt;&gt;c</c>, which belongs to nobody alone.
	/// </remarks>
	private static IEnumerable<MethodDefinitionHandle> GetMethodsOfOneUser(MetadataReader metadata, TypeDefinitionHandle handle)
	{
		TypeDefinition type = metadata.GetTypeDefinition(handle);
		string name = metadata.GetString(type.Name);
		bool hasOneUser = !type.GetDeclaringType().IsNil && name.StartsWith('<') && (!name.StartsWith("<>", StringComparison.Ordinal) || name.StartsWith("<>c__DisplayClass", StringComparison.Ordinal));
		if (!hasOneUser)
		{
			// Not in one line with the other result: an empty collection of its type would be a broken one.
			return [];
		}
		return type.GetMethods();
	}

	private static bool IsGenerated(MetadataReader metadata, StringHandle name)
	{
		return metadata.StringComparer.StartsWith(name, "<");
	}

	/// <summary>
	/// Reads which members and types the instructions of a method name.
	/// </summary>
	public static IReadOnlyList<EntityHandle> ReadOperands(MetadataFile library, MethodDefinitionHandle method)
	{
		int address = library.Metadata.GetMethodDefinition(method).RelativeVirtualAddress;
		if (address == 0)
		{
			return [];
		}
		List<EntityHandle> operands = [];
		try
		{
			BlobReader reader = library.GetMethodBody(address).GetILReader();
			while (reader.RemainingBytes > 0)
			{
				ILOpCode code = reader.DecodeOpCode();
				if (code.GetOperandType() is OperandType.Field or OperandType.Method or OperandType.Tok or OperandType.Type)
				{
					operands.Add(MetadataTokens.EntityHandle(reader.ReadInt32()));
				}
				else
				{
					reader.SkipOperand(code);
				}
			}
		}
		catch (BadImageFormatException)
		{
			// A broken body names nothing that could be found.
		}

		for (int i = 0; i < operands.Count; i++)
		{
			if (operands[i].Kind is HandleKind.MethodSpecification)
			{
				operands[i] = library.Metadata.GetMethodSpecification((MethodSpecificationHandle)operands[i]).Method;
			}
			else if (operands[i].Kind is HandleKind.TypeSpecification && FindGenericType(library.Metadata, (TypeSpecificationHandle)operands[i]) is { IsNil: false } type)
			{
				operands[i] = type;
			}
		}
		return operands;
	}

	/// <summary>
	/// The type of this library that a type with type arguments is made of.
	/// </summary>
	private static TypeDefinitionHandle FindGenericType(MetadataReader metadata, TypeSpecificationHandle handle)
	{
		BlobReader reader = metadata.GetBlobReader(metadata.GetTypeSpecification(handle).Signature);
		if (reader.RemainingBytes < 3 || reader.ReadByte() != GenericInstance)
		{
			return default;
		}
		reader.ReadByte();
		EntityHandle type = reader.ReadTypeHandle();
		return type.Kind is HandleKind.TypeDefinition ? (TypeDefinitionHandle)type : default;
	}
}
