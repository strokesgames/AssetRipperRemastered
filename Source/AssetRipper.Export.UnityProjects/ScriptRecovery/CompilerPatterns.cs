using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery;

/// <summary>
/// Rebuilds method bodies that the C# compiler generates, from metadata alone.
/// </summary>
/// <remarks>
/// These bodies contain no game logic, so they can be rebuilt exactly even when the original IL is gone (IL2CPP).
/// Keeping them in the compiler's form lets the decompiler show field-like events and auto-properties,
/// instead of explicit accessors next to a field of the same name, which does not compile.
/// </remarks>
public static class CompilerPatterns
{
	/// <summary>
	/// Finds the backing field of a field-like event: a field in the same type with the same name and type.
	/// </summary>
	public static FieldDefinition? GetFieldLikeEventBackingField(EventDefinition @event)
	{
		TypeDefinition? declaringType = @event.DeclaringType;
		if (declaringType is null || @event.EventType is null)
		{
			return null;
		}
		string eventTypeName = @event.EventType.FullName;
		foreach (FieldDefinition field in declaringType.Fields)
		{
			if (field.Name == @event.Name && field.Signature?.FieldType.FullName == eventTypeName)
			{
				return field;
			}
		}
		return null;
	}

	/// <summary>
	/// Fills an event accessor with the body the C# compiler generates for field-like events:
	/// a compare-exchange loop around <see cref="Delegate.Combine(Delegate, Delegate)"/> or <see cref="Delegate.Remove(Delegate, Delegate)"/>.
	/// </summary>
	/// <returns>False if the accessor does not have the expected shape.</returns>
	public static bool TryFillFieldLikeEventAccessor(MethodDefinition accessor, FieldDefinition backingField, bool isAdd)
	{
		ModuleDefinition? module = accessor.DeclaringModule;
		TypeSignature? delegateType = backingField.Signature?.FieldType;
		if (module is null || delegateType is null || accessor.Signature is null || accessor.Signature.ParameterTypes.Count != 1)
		{
			return false;
		}
		bool isStatic = accessor.IsStatic;
		if (isStatic != backingField.IsStatic)
		{
			return false;
		}

		IFieldDescriptor fieldReference = GetFieldReference(backingField);
		ITypeDefOrRef delegateTypeReference = delegateType.ToTypeDefOrRef();

		ReferenceImporter importer = module.DefaultImporter;
		IResolutionScope corLib = module.CorLibTypeFactory.CorLibScope;
		TypeReference systemDelegate = new(module, corLib, "System", "Delegate");
		TypeSignature systemDelegateSignature = systemDelegate.ToTypeSignature(false);
		MemberReference combine = new(systemDelegate, isAdd ? "Combine" : "Remove", MethodSignature.CreateStatic(systemDelegateSignature, [systemDelegateSignature, systemDelegateSignature]));

		TypeReference interlocked = new(module, corLib, "System.Threading", "Interlocked");
		GenericParameterSignature t = new(GenericParameterType.Method, 0);
		MemberReference compareExchange = new(interlocked, "CompareExchange", MethodSignature.CreateStatic(t, 1, [t.MakeByReferenceType(), t, t]));
		MethodSpecification compareExchangeOfDelegate = new(compareExchange, new GenericInstanceMethodSignature([delegateType]));

		CilMethodBody body = new();
		CilLocalVariable original = new(delegateType);
		CilLocalVariable comparand = new(delegateType);
		CilLocalVariable updated = new(delegateType);
		body.LocalVariables.Add(original);
		body.LocalVariables.Add(comparand);
		body.LocalVariables.Add(updated);
		body.InitializeLocals = true;

		CilInstructionCollection il = body.Instructions;
		if (isStatic)
		{
			il.Add(CilOpCodes.Ldsfld, fieldReference);
		}
		else
		{
			il.Add(CilOpCodes.Ldarg_0);
			il.Add(CilOpCodes.Ldfld, fieldReference);
		}
		il.Add(CilOpCodes.Stloc, original);
		CilInstruction loopStart = il.Add(CilOpCodes.Ldloc, original);
		il.Add(CilOpCodes.Stloc, comparand);
		il.Add(CilOpCodes.Ldloc, comparand);
		il.Add(CilOpCodes.Ldarg, accessor.Parameters[0]);
		il.Add(CilOpCodes.Call, importer.ImportMethod(combine));
		il.Add(CilOpCodes.Castclass, delegateTypeReference);
		il.Add(CilOpCodes.Stloc, updated);
		if (isStatic)
		{
			il.Add(CilOpCodes.Ldsflda, fieldReference);
		}
		else
		{
			il.Add(CilOpCodes.Ldarg_0);
			il.Add(CilOpCodes.Ldflda, fieldReference);
		}
		il.Add(CilOpCodes.Ldloc, updated);
		il.Add(CilOpCodes.Ldloc, comparand);
		il.Add(CilOpCodes.Call, compareExchangeOfDelegate);
		il.Add(CilOpCodes.Stloc, original);
		il.Add(CilOpCodes.Ldloc, original);
		il.Add(CilOpCodes.Ldloc, comparand);
		il.Add(CilOpCodes.Bne_Un, loopStart.CreateLabel());
		il.Add(CilOpCodes.Ret);

		accessor.CilMethodBody = body;
		return true;
	}

	/// <summary>
	/// A reference to a field, through the generic instance of its declaring type when the type is generic.
	/// </summary>
	private static IFieldDescriptor GetFieldReference(FieldDefinition field)
	{
		TypeDefinition declaringType = field.DeclaringType!;
		if (declaringType.GenericParameters.Count == 0)
		{
			return field;
		}
		TypeSignature[] arguments = new TypeSignature[declaringType.GenericParameters.Count];
		for (int i = 0; i < arguments.Length; i++)
		{
			arguments[i] = new GenericParameterSignature(GenericParameterType.Type, i);
		}
		GenericInstanceTypeSignature self = declaringType.MakeGenericInstanceType(declaringType.IsValueType, arguments);
		return new MemberReference(self.ToTypeDefOrRef(), field.Name, field.Signature);
	}

	/// <summary>
	/// True for the getter or setter of an auto-property, which only reads or writes its compiler-generated backing field.
	/// </summary>
	public static bool IsAutoPropertyAccessor(MethodDefinition method)
	{
		if (!method.IsGetMethod && !method.IsSetMethod)
		{
			return false;
		}
		TypeDefinition? declaringType = method.DeclaringType;
		if (declaringType is null)
		{
			return false;
		}
		foreach (PropertyDefinition property in declaringType.Properties)
		{
			if (property.GetMethod == method || property.SetMethod == method)
			{
				string backingField = $"<{property.Name}>k__BackingField";
				return declaringType.Fields.Any(f => f.Name == backingField);
			}
		}
		return false;
	}

	/// <summary>
	/// Nested closure, iterator and async state machine classes, and anonymous types.
	/// </summary>
	/// <remarks>
	/// Fixed size buffer types (<c>&lt;name&gt;e__FixedBuffer</c>) are not included, because fields refer to them.
	/// </remarks>
	public static bool IsCompilerGeneratedImplementationType(TypeDefinition type)
	{
		string? name = type.Name;
		if (name is null || !name.StartsWith('<'))
		{
			return false;
		}
		if (name.Contains("e__FixedBuffer", StringComparison.Ordinal) || name == "<Module>" || name.StartsWith("<PrivateImplementationDetails>", StringComparison.Ordinal))
		{
			return false;
		}
		return type.IsNested || name.StartsWith("<>f__AnonymousType", StringComparison.Ordinal);
	}

	/// <summary>
	/// Removes attributes that refer to compiler-generated state machine types.
	/// </summary>
	public static int RemoveStateMachineAttributes(MethodDefinition method)
	{
		int removed = 0;
		for (int i = method.CustomAttributes.Count - 1; i >= 0; i--)
		{
			if (method.CustomAttributes[i].Constructor?.DeclaringType?.FullName is
				"System.Runtime.CompilerServices.IteratorStateMachineAttribute"
				or "System.Runtime.CompilerServices.AsyncStateMachineAttribute"
				or "System.Runtime.CompilerServices.AsyncIteratorStateMachineAttribute"
				or "System.Diagnostics.DebuggerStepThroughAttribute")
			{
				method.CustomAttributes.RemoveAt(i);
				removed++;
			}
		}
		return removed;
	}

	public static bool IsEnumeratorType(TypeSignature? type)
	{
		return GetNonGenericName(type) is "System.Collections.IEnumerator" or "System.Collections.IEnumerable"
			or "System.Collections.Generic.IEnumerator`1" or "System.Collections.Generic.IEnumerable`1";
	}

	public static bool IsTaskType(TypeSignature? type)
	{
		return GetNonGenericName(type) is "System.Threading.Tasks.Task" or "System.Threading.Tasks.Task`1"
			or "System.Threading.Tasks.ValueTask" or "System.Threading.Tasks.ValueTask`1";
	}

	private static string? GetNonGenericName(TypeSignature? type)
	{
		return type switch
		{
			GenericInstanceTypeSignature generic => generic.GenericType.FullName,
			null => null,
			_ => type.FullName,
		};
	}

	/// <summary>
	/// Collects the full names of all types a signature refers to.
	/// </summary>
	public static void CollectTypeNames(TypeSignature? signature, HashSet<string> names)
	{
		switch (signature)
		{
			case null:
				return;
			case GenericInstanceTypeSignature generic:
				names.Add(generic.GenericType.FullName);
				foreach (TypeSignature argument in generic.TypeArguments)
				{
					CollectTypeNames(argument, names);
				}
				return;
			case TypeSpecificationSignature specification:
				CollectTypeNames(specification.BaseType, names);
				return;
			case FunctionPointerTypeSignature functionPointer:
				CollectTypeNames(functionPointer.Signature.ReturnType, names);
				foreach (TypeSignature parameter in functionPointer.Signature.ParameterTypes)
				{
					CollectTypeNames(parameter, names);
				}
				return;
			default:
				names.Add(signature.FullName);
				return;
		}
	}

	internal static bool HasAttribute(IHasCustomAttribute member, string fullName)
	{
		return member.CustomAttributes.Any(a => a.Constructor?.DeclaringType?.FullName == fullName);
	}

	internal static bool IsSerializedByUnity(FieldDefinition field)
	{
		if (field.IsStatic || field.IsLiteral || field.IsInitOnly || (field.Attributes & FieldAttributes.NotSerialized) != 0)
		{
			return false;
		}
		return field.IsPublic
			|| HasAttribute(field, "UnityEngine.SerializeField")
			|| HasAttribute(field, "UnityEngine.SerializeReference");
	}
}
