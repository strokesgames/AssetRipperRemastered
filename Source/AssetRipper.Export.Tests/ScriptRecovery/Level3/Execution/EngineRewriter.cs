using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using System.Collections.Concurrent;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// Gives the assemblies of the engine a body for every function that is only in the engine itself, so that they run without it.
/// </summary>
/// <remarks>
/// The body asks <see cref="HandlerField"/> of the class <see cref="HandlerType"/> with the name of the function, its arguments and the
/// type of the result. Everything else in the assemblies stays, because the native compiler puts the small methods of the engine into
/// their callers, and then only the functions below them can be compared.
/// </remarks>
/// <param name="isClosed">Whether to close every way out of the test, see <see cref="Sandbox"/>.</param>
internal sealed class EngineRewriter(bool isClosed = false)
{
	/// <summary>
	/// The class that each assembly gets.
	/// </summary>
	public const string HandlerType = "EngineFunctions";

	/// <summary>
	/// The field with the delegate that answers.
	/// </summary>
	public const string HandlerField = "handler";

	private readonly ConcurrentDictionary<string, byte[]> files = new(StringComparer.OrdinalIgnoreCase);

	/// <summary>
	/// The bytes of an assembly that can run.
	/// </summary>
	/// <param name="path">The original file. It stays as it is.</param>
	public byte[] Read(string path)
	{
		return files.GetOrAdd(path, Rewrite);
	}

	private byte[] Rewrite(string path)
	{
		ModuleDefinition module = ModuleDefinition.FromFile(path);
		if (!Rewrite(module))
		{
			return File.ReadAllBytes(path);
		}
		using MemoryStream stream = new();
		module.Write(stream);
		return stream.ToArray();
	}

	/// <summary>
	/// Changes a module.
	/// </summary>
	/// <returns>False if the module has nothing that needs a change.</returns>
	public bool Rewrite(ModuleDefinition module)
	{
		bool isChanged = isClosed && Sandbox.Close(module);
		MethodDefinition[] methods = [.. module.GetAllTypes().SelectMany(t => t.Methods).Where(IsInEngine)];
		MethodDefinition[] finalizers = [.. module.GetAllTypes().SelectMany(t => t.Methods).Where(m => m.Name == "Finalize" && m.IsVirtual && m.CilMethodBody is not null)];
		if (methods.Length + finalizers.Length == 0)
		{
			return isChanged;
		}

		CorLibTypeFactory core = module.CorLibTypeFactory;
		TypeReference type = new(core.CorLibScope, "System", "Type");
		TypeSignature function = new TypeReference(core.CorLibScope, "System", "Func`4").MakeGenericInstanceType(false, [core.String, core.Object.MakeSzArrayType(), type.ToTypeSignature(false), core.Object]);
		TypeDefinition holder = new(null, HandlerType, TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed, core.Object.Type);
		FieldDefinition field = new(HandlerField, FieldAttributes.Public | FieldAttributes.Static, function);
		holder.Fields.Add(field);
		module.TopLevelTypes.Add(holder);
		MemberReference invoke = function.ToTypeDefOrRef().CreateMemberReference("Invoke", MethodSignature.CreateInstance(
			new GenericParameterSignature(GenericParameterType.Type, 3), Enumerable.Range(0, 3).Select(i => new GenericParameterSignature(GenericParameterType.Type, i))));
		MemberReference getType = type.CreateMemberReference("GetTypeFromHandle", MethodSignature.CreateStatic(type.ToTypeSignature(false), [new TypeReference(core.CorLibScope, "System", "RuntimeTypeHandle").ToTypeSignature(true)]));
		foreach (MethodDefinition method in methods)
		{
			method.ImplAttributes &= ~MethodImplAttributes.InternalCall;
			AddBody(method, core, field, invoke, getType);
		}
		foreach (MethodDefinition finalizer in finalizers)
		{
			// They run at any time, and an exception in one of them ends the process.
			finalizer.CilMethodBody = new CilMethodBody();
			finalizer.CilMethodBody.Instructions.Add(CilOpCodes.Ret);
		}
		return true;
	}

	/// <summary>
	/// Functions of the engine, and the method of Unity 6 that makes an object of a number that such a function returned.
	/// </summary>
	private static bool IsInEngine(MethodDefinition method)
	{
		return method.IsInternalCall || method.Name == "UnmarshalUnityObject" && method.DeclaringType?.Name == "Unmarshal";
	}

	private static void AddBody(MethodDefinition method, CorLibTypeFactory core, FieldDefinition field, IMethodDescriptor invoke, IMethodDescriptor getType)
	{
		CilMethodBody body = new();
		CilInstructionCollection il = body.Instructions;
		CilLocalVariable arguments = new(core.Object.MakeSzArrayType());
		body.LocalVariables.Add(arguments);
		body.InitializeLocals = true;
		method.CilMethodBody = body;
		List<Parameter> parameters = [];
		if (method.Parameters.ThisParameter is { } self)
		{
			parameters.Add(self);
		}
		parameters.AddRange(method.Parameters);
		if (parameters.Count > method.Parameters.Count && method.DeclaringType is { IsValueType: false })
		{
			// The engine refuses a call without an object, however the call was made.
			il.Add(CilOpCodes.Ldarg_0);
			il.Add(CilOpCodes.Callvirt, core.Object.Type.CreateMemberReference("GetType", MethodSignature.CreateInstance(new TypeReference(core.CorLibScope, "System", "Type").ToTypeSignature(false))));
			il.Add(CilOpCodes.Pop);
		}

		il.Add(CilOpCodes.Ldc_I4, parameters.Count);
		il.Add(CilOpCodes.Newarr, core.Object.Type);
		il.Add(CilOpCodes.Stloc, arguments);
		for (int i = 0; i < parameters.Count; i++)
		{
			TypeSignature type = parameters[i].ParameterType;
			TypeSignature value = StripModifiers(type) is ByReferenceTypeSignature reference ? reference.BaseType : type;
			if (!CanBox(value))
			{
				continue;
			}
			il.Add(CilOpCodes.Ldloc, arguments);
			il.Add(CilOpCodes.Ldc_I4, i);
			il.Add(CilOpCodes.Ldarg, parameters[i]);
			if (value != type)
			{
				il.Add(CilOpCodes.Ldobj, value.ToTypeDefOrRef());
			}
			il.Add(CilOpCodes.Box, value.ToTypeDefOrRef());
			il.Add(CilOpCodes.Stelem_Ref);
		}

		TypeSignature result = method.Signature!.ReturnType;
		bool hasResult = result.ElementType is not ElementType.Void && CanBox(result) && StripModifiers(result) is not ByReferenceTypeSignature;
		il.Add(CilOpCodes.Ldsfld, field);
		il.Add(CilOpCodes.Ldstr, $"{method.DeclaringType!.Name}::{method.Name}");
		il.Add(CilOpCodes.Ldloc, arguments);
		if (hasResult)
		{
			il.Add(CilOpCodes.Ldtoken, result.ToTypeDefOrRef());
			il.Add(CilOpCodes.Call, getType);
		}
		else
		{
			il.Add(CilOpCodes.Ldnull);
		}
		il.Add(CilOpCodes.Callvirt, invoke);

		for (int i = 0; i < parameters.Count; i++)
		{
			// The engine only writes to a reference that is marked, all others are structures that it reads.
			if (parameters[i].Definition is { IsOut: true } && StripModifiers(parameters[i].ParameterType) is ByReferenceTypeSignature { BaseType: { } type } && CanBox(type))
			{
				il.Add(CilOpCodes.Ldarg, parameters[i]);
				il.Add(CilOpCodes.Ldloc, arguments);
				il.Add(CilOpCodes.Ldc_I4, i);
				il.Add(CilOpCodes.Ldelem_Ref);
				il.Add(CilOpCodes.Unbox_Any, type.ToTypeDefOrRef());
				il.Add(CilOpCodes.Stobj, type.ToTypeDefOrRef());
			}
		}
		if (hasResult)
		{
			il.Add(CilOpCodes.Unbox_Any, result.ToTypeDefOrRef());
		}
		else
		{
			il.Add(CilOpCodes.Pop);
			if (result.ElementType is not ElementType.Void)
			{
				CilLocalVariable empty = new(result);
				body.LocalVariables.Add(empty);
				il.Add(CilOpCodes.Ldloc, empty);
			}
		}
		il.Add(CilOpCodes.Ret);
		il.OptimizeMacros();
	}

	/// <summary>
	/// Pointers and structures that live only on the stack are not objects. The answer never hears of them.
	/// </summary>
	private static bool CanBox(TypeSignature type)
	{
		return StripModifiers(type) switch
		{
			PointerTypeSignature or FunctionPointerTypeSignature => false,
			GenericInstanceTypeSignature { GenericType: { } generic } => !IsOnlyOnStack(generic),
			TypeDefOrRefSignature { Type: { } plain } => !IsOnlyOnStack(plain),
			_ => true,
		};
	}

	private static bool IsOnlyOnStack(ITypeDefOrRef type)
	{
		return type is TypeDefinition { IsByRefLike: true } || type.Namespace == "System" && type.Name?.Value is "Span`1" or "ReadOnlySpan`1";
	}

	private static TypeSignature StripModifiers(TypeSignature type)
	{
		return type is CustomModifierTypeSignature modifier ? StripModifiers(modifier.BaseType) : type;
	}
}
