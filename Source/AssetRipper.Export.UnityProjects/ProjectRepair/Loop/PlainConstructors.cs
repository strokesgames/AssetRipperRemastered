using AssetRipper.Export.UnityProjects.ProjectRepair.Logic;
using ICSharpCode.Decompiler.Disassembler;
using ICSharpCode.Decompiler.Metadata;
using ICSharpCode.Decompiler.TypeSystem;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

/// <summary>
/// Recognizes constructors that nobody notices, because they only store values in the new object.
/// </summary>
/// <param name="libraries">The assemblies of the game.</param>
/// <param name="stubs">The methods without code.</param>
internal sealed class PlainConstructors(GameLibraries libraries, StubTokens stubs)
{
	private const int MaxDepth = 16;

	/// <summary>
	/// Whether a constructor only stores values and calls constructors that do the same.
	/// </summary>
	/// <remarks>
	/// A stub of the export has no code at all, so it is one too.
	/// </remarks>
	public bool IsPlain(IMethod constructor)
	{
		if (!constructor.IsConstructor || constructor.IsStatic || constructor.DeclaringTypeDefinition is not { } type)
		{
			return false;
		}
		if (type.IsKnownType(KnownTypeCode.Object))
		{
			return true;
		}
		string assembly = constructor.ParentModule?.AssemblyName ?? "";
		int token = MemberTokens.GetToken(constructor.MemberDefinition, assembly);
		return token != 0 && libraries.Find(assembly) is { } library && IsPlain(library, assembly, (MethodDefinitionHandle)MetadataTokens.EntityHandle(token), 0);
	}

	private bool IsPlain(MetadataFile library, string assembly, MethodDefinitionHandle handle, int depth)
	{
		if (stubs.Get(assembly).Contains(MetadataTokens.GetToken(handle)))
		{
			return true;
		}
		int address = library.Metadata.GetMethodDefinition(handle).RelativeVirtualAddress;
		if (address == 0 || depth > MaxDepth)
		{
			return false;
		}
		try
		{
			MethodBodyBlock body = library.GetMethodBody(address);
			if (!body.ExceptionRegions.IsEmpty)
			{
				return false;
			}
			BlobReader reader = body.GetILReader();
			while (reader.RemainingBytes > 0)
			{
				ILOpCode code = reader.DecodeOpCode();
				if (code is ILOpCode.Call or ILOpCode.Newobj)
				{
					if (!IsPlainCall(library, assembly, MetadataTokens.EntityHandle(reader.ReadInt32()), depth))
					{
						return false;
					}
				}
				else if (IsHarmless(code))
				{
					reader.SkipOperand(code);
				}
				else
				{
					return false;
				}
			}
			return true;
		}
		catch (BadImageFormatException)
		{
			return false;
		}
	}

	private bool IsPlainCall(MetadataFile library, string assembly, EntityHandle target, int depth)
	{
		MetadataReader metadata = library.Metadata;
		if (target.Kind is HandleKind.MethodDefinition)
		{
			MethodDefinitionHandle method = (MethodDefinitionHandle)target;
			return metadata.StringComparer.Equals(metadata.GetMethodDefinition(method).Name, ".ctor") && IsPlain(library, assembly, method, depth + 1);
		}
		if (target.Kind is not HandleKind.MemberReference)
		{
			return false;
		}
		MemberReference reference = metadata.GetMemberReference((MemberReferenceHandle)target);
		if (!metadata.StringComparer.Equals(reference.Name, ".ctor") || GetParameterCount(metadata, reference) != 0)
		{
			return false;
		}
		EntityHandle parent = reference.Parent;
		if (parent.Kind is HandleKind.TypeSpecification)
		{
			BlobReader reader = metadata.GetBlobReader(metadata.GetTypeSpecification((TypeSpecificationHandle)parent).Signature);
			// A type with type arguments: 0x15, class or structure, the type.
			parent = reader.RemainingBytes > 2 && reader.ReadByte() == 0x15 && reader.ReadByte() != 0 ? reader.ReadTypeHandle() : default;
		}
		if (parent.IsNil || parent.Kind is not HandleKind.TypeReference)
		{
			return false;
		}
		TypeReference type = metadata.GetTypeReference((TypeReferenceHandle)parent);
		string name = metadata.GetString(type.Name);
		string @namespace = metadata.GetString(type.Namespace);
		return @namespace is "System" && name is "Object" || PlainCollections.Contains(@namespace, name);
	}

	private static int GetParameterCount(MetadataReader metadata, MemberReference reference)
	{
		BlobReader reader = metadata.GetBlobReader(reference.Signature);
		SignatureHeader header = reader.ReadSignatureHeader();
		if (header.IsGeneric)
		{
			reader.ReadCompressedInteger();
		}
		return reader.ReadCompressedInteger();
	}

	/// <summary>
	/// Instructions that only move values around and into fields of the new object. None of them can throw there or start other code.
	/// </summary>
	private static bool IsHarmless(ILOpCode code)
	{
		return code is ILOpCode.Nop or ILOpCode.Ret or ILOpCode.Dup or ILOpCode.Pop or ILOpCode.Ldnull or ILOpCode.Ldstr or ILOpCode.Stfld or ILOpCode.Initobj
			or ILOpCode.Ldarg or ILOpCode.Ldarg_s or ILOpCode.Ldarg_0 or ILOpCode.Ldarg_1 or ILOpCode.Ldarg_2 or ILOpCode.Ldarg_3
			or ILOpCode.Ldloc or ILOpCode.Ldloc_s or ILOpCode.Ldloc_0 or ILOpCode.Ldloc_1 or ILOpCode.Ldloc_2 or ILOpCode.Ldloc_3 or ILOpCode.Ldloca or ILOpCode.Ldloca_s
			or ILOpCode.Stloc or ILOpCode.Stloc_s or ILOpCode.Stloc_0 or ILOpCode.Stloc_1 or ILOpCode.Stloc_2 or ILOpCode.Stloc_3
			or ILOpCode.Ldc_i4 or ILOpCode.Ldc_i4_s or ILOpCode.Ldc_i4_m1 or (>= ILOpCode.Ldc_i4_0 and <= ILOpCode.Ldc_i4_8) or ILOpCode.Ldc_i8 or ILOpCode.Ldc_r4 or ILOpCode.Ldc_r8
			or ILOpCode.Conv_i or ILOpCode.Conv_u or ILOpCode.Conv_i1 or ILOpCode.Conv_i2 or ILOpCode.Conv_i4 or ILOpCode.Conv_i8 or ILOpCode.Conv_r4 or ILOpCode.Conv_r8
			or ILOpCode.Conv_u1 or ILOpCode.Conv_u2 or ILOpCode.Conv_u4 or ILOpCode.Conv_u8;
	}
}
