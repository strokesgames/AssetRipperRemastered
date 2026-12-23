using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;

/// <summary>
/// Rebuilds method bodies that the C# compiler generates the same way every time, from metadata alone.
/// </summary>
/// <remarks>
/// Each pattern checks the compiler's naming and member layout exactly, so a body is only rebuilt when it can only be the generated one:
/// <list type="bullet">
/// <item>an iterator's <c>IEnumerator.Reset</c>, which always throws <see cref="NotSupportedException"/>;</item>
/// <item>an iterator's <c>Current</c> getters, which return the <c>&lt;&gt;2__current</c> field;</item>
/// <item>the static constructor of a lambda cache class <c>&lt;&gt;c</c>, which creates its singleton <c>&lt;&gt;9</c>;</item>
/// <item>the constructor of a class for lambda expressions, <c>&lt;&gt;c</c> or <c>&lt;&gt;c__DisplayClass</c>, which does nothing;</item>
/// <item>an anonymous type's property getters and constructor.</item>
/// </list>
/// </remarks>
public static class CompilerGeneratedBodies
{
	public static bool TryRebuild(MethodDefinition method, [NotNullWhen(true)] out string? pattern)
	{
		pattern = null;
		if (method.DeclaringType is not { } type || method.CilMethodBody is null || type.Name?.Value is not { } typeName)
		{
			return false;
		}
		if (IsIterator(type, typeName))
		{
			if (method.Name == "System.Collections.IEnumerator.Reset" && method.Parameters.Count == 0)
			{
				pattern = "iterator Reset";
				return TryEmitThrowNotSupported(method);
			}
			if (method.Name?.Value is { } name && name.StartsWith("System.Collections", StringComparison.Ordinal) && name.EndsWith(".get_Current", StringComparison.Ordinal)
				&& method.Parameters.Count == 0)
			{
				pattern = "iterator Current";
				return TryEmitReturnCurrent(method, type);
			}
			return false;
		}
		if (typeName == "<>c" && method.IsConstructor && method.IsStatic && type.GenericParameters.Count == 0)
		{
			pattern = "lambda cache initializer";
			return TryEmitLambdaCacheInitializer(method, type);
		}
		bool isClosure = typeName == "<>c" || typeName.StartsWith("<>c__DisplayClass", StringComparison.Ordinal);
		if (isClosure && method.IsConstructor && !method.IsStatic && method.Parameters.Count == 0 && type.BaseType?.FullName == "System.Object")
		{
			pattern = "closure constructor";
			Emit(method, [.. CallObjectConstructor(method), new CilInstruction(CilOpCodes.Ret)]);
			return true;
		}
		if (typeName.StartsWith("<>f__AnonymousType", StringComparison.Ordinal))
		{
			if (method.IsConstructor && !method.IsStatic)
			{
				pattern = "anonymous type constructor";
				return TryEmitAnonymousTypeConstructor(method, type);
			}
			if (method.IsGetMethod && method.Name?.Value is { } getter && getter.StartsWith("get_", StringComparison.Ordinal) && method.Parameters.Count == 0)
			{
				pattern = "anonymous type property";
				return TryEmitAnonymousTypeGetter(method, type, getter[4..]);
			}
		}
		return false;
	}

	/// <summary>
	/// An iterator class: a compiler-generated nested class named like <c>&lt;Method&gt;d__N</c> that implements <see cref="System.Collections.IEnumerator"/>.
	/// The class of a local function or a lambda expression has no number.
	/// </summary>
	private static bool IsIterator(TypeDefinition type, string typeName)
	{
		return typeName.StartsWith('<') && (typeName.Contains(">d__", StringComparison.Ordinal) || typeName.EndsWith(">d", StringComparison.Ordinal) || typeName.Contains(">d`", StringComparison.Ordinal))
			&& type.IsNested
			&& type.Fields.Any(f => f.Name == "<>1__state")
			&& type.Interfaces.Any(i => i.Interface?.FullName == "System.Collections.IEnumerator");
	}

	private static bool TryEmitThrowNotSupported(MethodDefinition method)
	{
		if (method.Signature!.ReturnType.ElementType != ElementType.Void)
		{
			return false;
		}
		ModuleDefinition module = method.DeclaringModule!;
		TypeReference exception = new(module, module.CorLibTypeFactory.CorLibScope, "System", "NotSupportedException");
		MemberReference constructor = exception.CreateMemberReference(".ctor", MethodSignature.CreateInstance(module.CorLibTypeFactory.Void));
		Emit(method,
		[
			new CilInstruction(CilOpCodes.Newobj, module.DefaultImporter.ImportMethod(constructor)),
			new CilInstruction(CilOpCodes.Throw),
		]);
		return true;
	}

	private static bool TryEmitReturnCurrent(MethodDefinition method, TypeDefinition type)
	{
		if (type.Fields.FirstOrDefault(f => f.Name == "<>2__current" && !f.IsStatic) is not { } current)
		{
			return false;
		}
		TypeSignature returnType = method.Signature!.ReturnType;
		TypeSignature fieldType = current.Signature!.FieldType;
		List<CilInstruction> il = [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Ldfld, InstanceField(type, current))];
		if (!SignatureComparer.Default.Equals(returnType, fieldType))
		{
			if (returnType.ElementType != ElementType.Object)
			{
				return false;
			}
			if (fieldType.IsValueType || fieldType is GenericParameterSignature)
			{
				il.Add(new CilInstruction(CilOpCodes.Box, fieldType.ToTypeDefOrRef()));
			}
		}
		il.Add(new CilInstruction(CilOpCodes.Ret));
		Emit(method, il);
		return true;
	}

	private static bool TryEmitLambdaCacheInitializer(MethodDefinition method, TypeDefinition type)
	{
		if (type.Fields.FirstOrDefault(f => f.Name == "<>9" && f.IsStatic) is not { } singleton
			|| singleton.Signature!.FieldType is not TypeDefOrRefSignature { Type: { } singletonType }
			|| !SignatureComparer.Default.Equals(singletonType, type)
			|| type.Methods.FirstOrDefault(m => m.IsConstructor && !m.IsStatic && m.Parameters.Count == 0) is not { } constructor)
		{
			return false;
		}
		Emit(method,
		[
			new CilInstruction(CilOpCodes.Newobj, constructor),
			new CilInstruction(CilOpCodes.Stsfld, singleton),
			new CilInstruction(CilOpCodes.Ret),
		]);
		return true;
	}

	private static bool TryEmitAnonymousTypeGetter(MethodDefinition method, TypeDefinition type, string propertyName)
	{
		if (type.Fields.FirstOrDefault(f => f.Name == $"<{propertyName}>i__Field" && !f.IsStatic) is not { } field
			|| !SignatureComparer.Default.Equals(field.Signature!.FieldType, method.Signature!.ReturnType))
		{
			return false;
		}
		Emit(method,
		[
			new CilInstruction(CilOpCodes.Ldarg_0),
			new CilInstruction(CilOpCodes.Ldfld, InstanceField(type, field)),
			new CilInstruction(CilOpCodes.Ret),
		]);
		return true;
	}

	private static CilInstruction[] CallObjectConstructor(MethodDefinition method)
	{
		ModuleDefinition module = method.DeclaringModule!;
		MemberReference constructor = module.CorLibTypeFactory.Object.Type
			.CreateMemberReference(".ctor", MethodSignature.CreateInstance(module.CorLibTypeFactory.Void));
		return [new(CilOpCodes.Ldarg_0), new(CilOpCodes.Call, module.DefaultImporter.ImportMethod(constructor))];
	}

	private static bool TryEmitAnonymousTypeConstructor(MethodDefinition method, TypeDefinition type)
	{
		if (type.BaseType?.FullName != "System.Object" || method.Parameters.Count != type.Fields.Count(f => !f.IsStatic))
		{
			return false;
		}
		List<CilInstruction> il = [.. CallObjectConstructor(method)];
		foreach (AsmResolver.DotNet.Collections.Parameter parameter in method.Parameters)
		{
			if (type.Fields.FirstOrDefault(f => f.Name == $"<{parameter.Name}>i__Field" && !f.IsStatic) is not { } field
				|| !SignatureComparer.Default.Equals(field.Signature!.FieldType, parameter.ParameterType))
			{
				return false;
			}
			il.Add(new CilInstruction(CilOpCodes.Ldarg_0));
			il.Add(new CilInstruction(CilOpCodes.Ldarg, parameter));
			il.Add(new CilInstruction(CilOpCodes.Stfld, InstanceField(type, field)));
		}
		il.Add(new CilInstruction(CilOpCodes.Ret));
		Emit(method, il);
		return true;
	}

	/// <summary>
	/// A reference to a field of a generic type, instantiated with the type's own generic parameters, as used inside the type.
	/// </summary>
	private static IFieldDescriptor InstanceField(TypeDefinition type, FieldDefinition field)
	{
		if (type.GenericParameters.Count == 0)
		{
			return field;
		}
		TypeSignature[] arguments = type.GenericParameters
			.Select((_, index) => (TypeSignature)new GenericParameterSignature(GenericParameterType.Type, index))
			.ToArray();
		GenericInstanceTypeSignature instance = type.MakeGenericInstanceType(type.IsValueType, arguments);
		return new MemberReference(instance.ToTypeDefOrRef(), field.Name, field.Signature);
	}

	private static void Emit(MethodDefinition method, List<CilInstruction> il)
	{
		CilMethodBody body = method.CilMethodBody!;
		body.Instructions.Clear();
		body.ExceptionHandlers.Clear();
		body.LocalVariables.Clear();
		body.Instructions.AddRange(il);
		body.Instructions.OptimizeMacros();
		body.MaxStack = (ushort)body.ComputeMaxStack();
	}
}
