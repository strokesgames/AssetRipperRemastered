using System.Collections;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// Objects, arguments and static fields with random values. The same seed makes the same world for two builds of an assembly.
/// </summary>
/// <remarks>
/// One object is often used twice, because code can be wrong only if two references name the same place. The world also answers for
/// everything that is outside of the code: the engine and the delegates that it made itself. It writes down each question.
/// </remarks>
internal sealed class RandomWorld
{
	private const int MaximumDepth = 4;
	private const int MaximumObjects = 60;

	private readonly Random random;
	private readonly RandomValues values;
	private readonly WorldTypes types;
	private readonly Type[] casts;
	private readonly List<object> pool = [];
	private readonly List<Place> places = [];
	private readonly Dictionary<Type, List<object>> structures = [];
	private readonly Dictionary<Delegate, int> delegates = new(ReferenceEqualityComparer.Instance);
	private readonly List<object?> calls = [];

	/// <summary>
	/// The calls that left the code: a name, then the arguments.
	/// </summary>
	public IReadOnlyList<object?> Calls => calls;

	/// <param name="types">The types of the assembly.</param>
	/// <param name="hints">The constants of the method that runs.</param>
	/// <param name="seed">Decides about all values.</param>
	public RandomWorld(WorldTypes types, ValueHints hints, int seed)
	{
		this.types = types;
		random = new Random(seed);
		values = new RandomValues(random, hints);
		casts = [.. hints.Types.Select(types.Find).Where(t => t is { IsAbstract: false, ContainsGenericParameters: false }).Select(t => t!)];
	}

	/// <summary>
	/// Fills static fields.
	/// </summary>
	public void FillStaticFields(IEnumerable<FieldInfo> fields)
	{
		foreach (FieldInfo field in fields)
		{
			if (TryCreate(field.FieldType, 1, out object? value))
			{
				field.SetValue(null, value);
			}
		}
	}

	/// <summary>
	/// The number of a delegate that the world made, or null.
	/// </summary>
	public int? FindDelegate(Delegate value)
	{
		return delegates.TryGetValue(value, out int number) ? number : null;
	}

	/// <summary>
	/// Makes the object that a method runs on.
	/// </summary>
	/// <param name="type">The type of the method.</param>
	/// <param name="fill">Whether to fill the fields. A constructor gets an empty object.</param>
	/// <param name="value">The object.</param>
	/// <returns>False if there are no objects of the type.</returns>
	public bool TryCreateTarget(Type type, bool fill, [NotNullWhen(true)] out object? value)
	{
		value = null;
		if (type.IsByRefLike)
		{
			return false;
		}
		if (type.IsAbstract)
		{
			Type[] candidates = types.FindClasses(type);
			if (candidates.Length == 0)
			{
				return false;
			}
			type = candidates[random.Next(candidates.Length)];
		}
		value = CreateObject(type, 0, fill);
		if (type.IsValueType)
		{
			places.Add(new Place(value, null, -1));
		}
		return true;
	}

	/// <summary>
	/// Makes a variable for an argument that is passed by reference. It can be a part of an object that the method also reaches in
	/// another way, or the variable of another argument.
	/// </summary>
	/// <returns>False if the world knows no value of the type.</returns>
	public bool TryCreatePlace(Type type, [NotNullWhen(true)] out Place? place)
	{
		place = null;
		if (type.IsByRefLike || type.IsPointer)
		{
			return false;
		}
		int choice = random.Next(6);
		Place[] known = choice switch
		{
			0 or 1 => [.. places.Where(p => p.Type == type)],
			2 or 3 => [.. pool.Where(o => o.GetType().Namespace?.StartsWith("System", StringComparison.Ordinal) is not true).SelectMany(o => WorldTypes.GetFields(o.GetType()).Where(f => f.FieldType == type && !f.IsInitOnly).Select(f => new Place(o, f, -1)))],
			4 => [.. pool.Where(o => o is Array { Length: > 0 } && o.GetType() == type.MakeArrayType()).Select(o => new Place(o, null, random.Next(((Array)o).Length)))],
			_ => [],
		};
		if (known.Length > 0)
		{
			place = known[random.Next(known.Length)];
		}
		else
		{
			if (!TryCreate(type, 1, out object? value))
			{
				return false;
			}
			Array variable = Array.CreateInstance(type, 1);
			variable.SetValue(value, 0);
			place = new Place(variable, null, 0);
		}
		places.Add(place);
		return true;
	}

	/// <summary>
	/// Makes a value.
	/// </summary>
	/// <returns>False if the world knows no value of the type.</returns>
	public bool TryCreate(Type type, int depth, out object? value)
	{
		value = null;
		if (type.IsByRef || type.IsPointer || type.IsFunctionPointer || type.IsByRefLike || type.ContainsGenericParameters)
		{
			return false;
		}
		if (type == typeof(string))
		{
			value = values.CreateText();
			return true;
		}
		if (type.IsEnum)
		{
			Array known = Enum.GetValuesAsUnderlyingType(type);
			value = Enum.ToObject(type, known.Length > 0 && random.Next(5) > 0 ? known.GetValue(random.Next(known.Length))! : random.Next(12));
			return true;
		}
		if (type == typeof(IntPtr) || type == typeof(UIntPtr))
		{
			// Objects of the engine have such a field, and zero means that the object is destroyed.
			IntPtr address = random.Next(4) == 0 ? IntPtr.Zero : EngineMemory.GetAddress(pool.Count);
			value = type == typeof(IntPtr) ? address : (UIntPtr)(ulong)address;
			return true;
		}
		if (type.IsPrimitive)
		{
			value = values.CreatePrimitive(type);
			return true;
		}
		if (type == typeof(decimal))
		{
			value = (decimal)random.Next(-1000, 1000) / 8;
			return true;
		}
		if (Nullable.GetUnderlyingType(type) is { } underlying)
		{
			return random.Next(3) == 0 || TryCreate(underlying, depth, out value);
		}
		if (type.IsValueType)
		{
			value = CreateStructure(type, depth);
			return true;
		}
		return TryCreateReference(type, depth, out value);
	}

	/// <summary>
	/// Answers a call of the engine.
	/// </summary>
	/// <param name="name">The function.</param>
	/// <param name="arguments">The arguments. An answer can go into them.</param>
	/// <param name="result">The type of the result, or null.</param>
	public object? AnswerEngine(string name, object?[] arguments, Type? result)
	{
		switch (name)
		{
			case "Object::GetOffsetOfInstanceIDInCPlusPlusObject":
				return EngineMemory.NumberOffset;
			case "Object::CurrentThreadIsMainThread":
				return true;
		}
		calls.Add(name);
		calls.AddRange(arguments);
		if (name is "Component::GetComponentFastPath" or "GameObject::GetComponentFastPath" or "GameObject::TryGetComponentFastPath" && arguments is [_, Type component, IntPtr address])
		{
			AnswerComponent(component, address);
		}
		for (int i = 0; i < arguments.Length; i++)
		{
			// Only those that the function writes to are read again.
			if (arguments[i] is ValueType value)
			{
				arguments[i] = CreateAnswer(value.GetType());
			}
		}
		return result is null ? null : CreateAnswer(result);
	}

	/// <summary>
	/// The generic methods for components pass the address behind a variable on the stack, and the engine writes the variable.
	/// </summary>
	private void AnswerComponent(Type component, IntPtr address)
	{
		object? answer = TryCreate(component, 1, out object? value) ? value : null;
		Unsafe.AddByteOffset(ref Unsafe.NullRef<object?>(), address - IntPtr.Size) = answer;
	}

	private object? CreateAnswer(Type type)
	{
		if (type != typeof(IntPtr) && type != typeof(UIntPtr) && TryCreate(type, 1, out object? value) && (value is not null || !type.IsValueType || Nullable.GetUnderlyingType(type) is not null))
		{
			return value;
		}
		return type.IsValueType ? RuntimeHelpers.GetUninitializedObject(type) : null;
	}

	private object CreateObject(Type type, int depth, bool fill)
	{
		object result = RuntimeHelpers.GetUninitializedObject(type);
		if (!type.IsValueType)
		{
			// A finalizer would call the engine.
			GC.SuppressFinalize(result);
			pool.Add(result);
		}
		if (fill)
		{
			foreach (FieldInfo field in WorldTypes.GetFields(type))
			{
				if (field.FieldType is { IsInterface: true, Namespace: "System.Collections.Generic" } && field.DeclaringType!.Assembly == typeof(object).Assembly)
				{
					// A collection of the class library around another one. If that is the collection itself, it asks itself forever.
					field.SetValue(result, CreateCollection(field.FieldType, depth + 1));
					continue;
				}
				if (TryCreate(field.FieldType, depth + 1, out object? value))
				{
					// The compiler knows that this one is never null, and calls methods on it without a check.
					if (value is null && field.Name == "<>4__this" && TryCreateTarget(field.FieldType, true, out object? owner))
					{
						value = owner;
					}
					field.SetValue(result, value);
				}
			}
		}
		return result;
	}

	/// <summary>
	/// Makes a structure, which is a copy of another one now and then. Otherwise two of them would never be equal.
	/// </summary>
	private object CreateStructure(Type type, int depth)
	{
		if (!structures.TryGetValue(type, out List<object>? known))
		{
			structures.Add(type, known = []);
		}
		if (known.Count > 0 && random.Next(4) == 0)
		{
			return known[random.Next(known.Count)];
		}
		// The length of memory that is not there would lead to other memory.
		object result = CreateObject(type, depth, !WorldTypes.GetFields(type).Any(f => f.FieldType.IsPointer));
		known.Add(result);
		return result;
	}

	private bool TryCreateReference(Type type, int depth, out object? value)
	{
		value = null;
		int choice = random.Next(10);
		if (choice == 0 && depth > 0)
		{
			return true;
		}
		if (choice > 6 && depth <= MaximumDepth && casts.Where(t => t != type && type.IsAssignableFrom(t)).ToArray() is { Length: > 0 } wanted)
		{
			return TryCreate(wanted[random.Next(wanted.Length)], depth, out value);
		}
		if (choice < 4 && type != typeof(object) && pool.Where(type.IsInstanceOfType).ToArray() is { Length: > 0 } known)
		{
			value = known[random.Next(known.Length)];
			return true;
		}
		if (depth > MaximumDepth || pool.Count > MaximumObjects)
		{
			return true;
		}
		if (type == typeof(object))
		{
			Type[] simple = [typeof(int), typeof(float), typeof(string), typeof(bool), typeof(int[]), typeof(int), typeof(long)];
			Type chosen = random.Next(2) == 0 && types.Classes.Length > 0 ? types.Classes[random.Next(types.Classes.Length)] : simple[random.Next(simple.Length)];
			return TryCreate(chosen, depth, out value);
		}
		if (type.IsArray)
		{
			value = CreateArray(type, depth);
			return true;
		}
		if (type.IsSubclassOf(typeof(Delegate)))
		{
			if (type.GetMethod("Invoke") is not { } invoke || invoke.GetParameters().Select(p => p.ParameterType).Append(invoke.ReturnType).Any(t => t.IsPointer || t.IsFunctionPointer || t.IsByRefLike))
			{
				// Nothing can write down such a value.
				return true;
			}
			value = CreateDelegate(type);
			return true;
		}
		if (type == typeof(Exception))
		{
			value = new InvalidOperationException("given");
			return true;
		}
		if (type.Namespace == "System.Collections.Generic")
		{
			value = CreateCollection(type, depth);
			return true;
		}
		Type[] candidates = types.FindClasses(type);
		if (candidates.Length > 0)
		{
			value = CreateObject(candidates[random.Next(candidates.Length)], depth, true);
		}
		else if (!type.IsAbstract && !type.IsInterface && type.Assembly != typeof(object).Assembly)
		{
			value = CreateObject(type, depth, true);
		}
		else
		{
			// It stays null in both builds if the world does not know the type.
			object[] others = [random.Next(5), "text", StringComparer.Ordinal, Comparer<int>.Default, new MemoryStream(), new List<string> { "a", "b" }];
			value = others.FirstOrDefault(type.IsInstanceOfType);
		}
		return true;
	}

	private Array CreateArray(Type type, int depth)
	{
		Type element = type.GetElementType()!;
		int[] lengths = [.. Enumerable.Range(0, type.GetArrayRank()).Select(_ => random.Next(7))];
		Array result = Array.CreateInstance(element, lengths);
		pool.Add(result);
		int[] position = new int[lengths.Length];
		for (int i = 0; i < result.Length; i++)
		{
			for (int j = lengths.Length - 1, rest = i; j >= 0; j--)
			{
				position[j] = rest % lengths[j];
				rest /= lengths[j];
			}
			if (TryCreate(element, depth + 1, out object? value))
			{
				result.SetValue(value, position);
			}
		}
		return result;
	}

	private object? CreateCollection(Type type, int depth)
	{
		if (type.IsInterface)
		{
			Type[] arguments = type.GetGenericArguments();
			type = type.Name switch
			{
				"IEnumerable`1" or "ICollection`1" or "IList`1" or "IReadOnlyList`1" or "IReadOnlyCollection`1" => typeof(List<>).MakeGenericType(arguments),
				"IDictionary`2" or "IReadOnlyDictionary`2" => typeof(Dictionary<,>).MakeGenericType(arguments),
				_ => type,
			};
		}
		if (type.IsAbstract || type.IsInterface || type.IsNested || type.GetConstructor(Type.EmptyTypes) is null)
		{
			return null;
		}
		object result = Activator.CreateInstance(type)!;
		string[] names = ["Add", "Enqueue", "Push"];
		Type[] items = type.GetGenericArguments();
		if (names.Select(n => type.GetMethod(n, items)).FirstOrDefault(m => m is not null) is { } add)
		{
			for (int count = random.Next(6); count > 0; count--)
			{
				object?[] item = new object?[items.Length];
				bool isKnown = true;
				for (int i = 0; i < items.Length; i++)
				{
					isKnown &= TryCreate(items[i], depth + 1, out item[i]);
				}
				if (isKnown && !(items.Length == 2 && (item[0] is null || ((IDictionary)result).Contains(item[0]!))))
				{
					add.Invoke(result, item);
				}
			}
		}
		pool.Add(result);
		return result;
	}

	/// <summary>
	/// Makes a delegate that writes down its calls and answers with a random value.
	/// </summary>
	private Delegate CreateDelegate(Type type)
	{
		MethodInfo invoke = type.GetMethod("Invoke")!;
		int number = delegates.Count;
		ParameterExpression[] parameters = [.. invoke.GetParameters().Select(p => Expression.Parameter(p.ParameterType))];
		Expression arguments = Expression.NewArrayInit(typeof(object), parameters.Select(p => Expression.Convert(p, typeof(object))));
		Expression call = Expression.Call(Expression.Constant(this), typeof(RandomWorld).GetMethod(nameof(AnswerDelegate), BindingFlags.Instance | BindingFlags.NonPublic)!, Expression.Constant(number), arguments, Expression.Constant(invoke.ReturnType, typeof(Type)));
		Expression body = invoke.ReturnType == typeof(void) ? Expression.Block(typeof(void), call) : Expression.Convert(call, invoke.ReturnType);
		Delegate result = Expression.Lambda(type, body, parameters).Compile(true);
		delegates.Add(result, number);
		return result;
	}

	private object? AnswerDelegate(int number, object?[] arguments, Type returnType)
	{
		calls.Add($"delegate {number}");
		calls.AddRange(arguments);
		return returnType == typeof(void) ? null : CreateAnswer(returnType);
	}
}
