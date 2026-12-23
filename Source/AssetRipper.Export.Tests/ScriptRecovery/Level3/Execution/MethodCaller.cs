using System.Reflection;
using System.Reflection.Emit;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// Calls methods with real references, which reflection cannot do.
/// </summary>
/// <remarks>
/// Reflection copies an argument that is passed by reference to a variable of its own. So a reference would never lead to a field of an
/// object that the method knows, and two references would never lead to the same place. A method with overrides is called as it is.
/// </remarks>
internal sealed class MethodCaller
{
	private delegate object? Call(object? target, object?[] arguments, object? replacement);

	private readonly Dictionary<MethodBase, Call> calls = [];

	/// <summary>
	/// Calls a method.
	/// </summary>
	/// <param name="method">The method. It can be a constructor, which then runs on an object that exists.</param>
	/// <param name="target">The object, or null if the method is static. A structure is changed inside its box.</param>
	/// <param name="arguments">The arguments, each of which is a <see cref="Place"/> if it is passed by reference.</param>
	/// <param name="replacement">
	/// What the caller writes to the place if the method returns a reference. Only so it can be seen which place it is.
	/// </param>
	/// <returns>The result, or null if there is none.</returns>
	public object? Invoke(MethodBase method, object? target, object?[] arguments, object? replacement)
	{
		if (calls.TryGetValue(method, out Call? known))
		{
			return known.Invoke(target, arguments, replacement);
		}
		Call call = Create(method, arguments);
		if (!arguments.Any(a => a is Place))
		{
			calls.Add(method, call);
		}
		return call.Invoke(target, arguments, replacement);
	}

	/// <summary>
	/// Whether the caller can write to the place that a method returns.
	/// </summary>
	public static bool ReturnsPlace(MethodBase method)
	{
		return method is MethodInfo { ReturnType.IsByRef: true } info && !info.ReturnParameter.GetRequiredCustomModifiers().Any(m => m.Name == "InAttribute");
	}

	private static Call Create(MethodBase method, object?[] arguments)
	{
		DynamicMethod caller = new("Call", typeof(object), [typeof(object), typeof(object[]), typeof(object)], method.Module, true);
		ILGenerator il = caller.GetILGenerator();
		if (!method.IsStatic)
		{
			il.Emit(OpCodes.Ldarg_0);
			il.Emit(method.DeclaringType!.IsValueType ? OpCodes.Unbox : OpCodes.Castclass, method.DeclaringType);
		}
		ParameterInfo[] parameters = method.GetParameters();
		for (int i = 0; i < parameters.Length; i++)
		{
			il.Emit(OpCodes.Ldarg_1);
			il.Emit(OpCodes.Ldc_I4, i);
			il.Emit(OpCodes.Ldelem_Ref);
			if (arguments[i] is Place place)
			{
				LoadAddress(il, place, parameters[i].ParameterType.GetElementType()!);
			}
			else
			{
				il.Emit(OpCodes.Unbox_Any, parameters[i].ParameterType);
			}
		}

		if (method is ConstructorInfo constructor)
		{
			il.Emit(OpCodes.Call, constructor);
			il.Emit(OpCodes.Ldnull);
		}
		else
		{
			MethodInfo info = (MethodInfo)method;
			il.Emit(OpCodes.Call, info);
			LoadResult(il, info);
		}
		il.Emit(OpCodes.Ret);
		return caller.CreateDelegate<Call>();
	}

	private static void LoadAddress(ILGenerator il, Place place, Type type)
	{
		il.Emit(OpCodes.Castclass, typeof(Place));
		il.Emit(OpCodes.Call, typeof(Place).GetProperty(nameof(Place.Owner))!.GetMethod!);
		if (place.Field is { } field)
		{
			il.Emit(OpCodes.Castclass, field.DeclaringType!);
			il.Emit(OpCodes.Ldflda, field);
		}
		else if (place.Index >= 0)
		{
			il.Emit(OpCodes.Castclass, type.MakeArrayType());
			il.Emit(OpCodes.Ldc_I4, place.Index);
			il.Emit(OpCodes.Ldelema, type);
		}
		else
		{
			il.Emit(OpCodes.Unbox, type);
		}
	}

	private static void LoadResult(ILGenerator il, MethodInfo method)
	{
		Type type = method.ReturnType;
		if (type == typeof(void))
		{
			il.Emit(OpCodes.Ldnull);
		}
		else if (!type.IsByRef)
		{
			il.Emit(OpCodes.Box, type);
		}
		else
		{
			Type value = type.GetElementType()!;
			LocalBuilder place = il.DeclareLocal(type);
			il.Emit(OpCodes.Stloc, place);
			il.Emit(OpCodes.Ldloc, place);
			il.Emit(OpCodes.Ldobj, value);
			il.Emit(OpCodes.Box, value);
			if (ReturnsPlace(method))
			{
				il.Emit(OpCodes.Ldloc, place);
				il.Emit(OpCodes.Ldarg_2);
				il.Emit(OpCodes.Unbox_Any, value);
				il.Emit(OpCodes.Stobj, value);
			}
		}
	}
}
