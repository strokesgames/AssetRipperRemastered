using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// Finds the members that a compiler made, such as the class of an iterator, in the compiled scripts, where they can have other names.
/// </summary>
/// <remarks>
/// A compiler numbers what it makes, and another order of the members or another compiler gives other numbers. But the methods of the
/// source use these members. So the search starts at the methods that the source names, pairs what both versions use, and goes on with
/// the methods that it finds in this way. If a method uses several of them, those belong together whose code names the same things. A
/// wrong pair makes a method look different, never equal.
/// <para>
/// An obfuscator takes the names of the compiler away, but not its attribute. The decompiler then writes a method with it as a lambda
/// expression where it is used, and once more as a method. The recovered body belongs to the lambda expression.
/// </para>
/// <para>
/// The linker of the game keeps one of several methods with the same code, and puts small methods into their callers. So two methods of
/// the game can use the same lambda expression, and the compiled scripts have a copy for each of them. One method can also have it twice,
/// because the native compiler copied the code behind a branch. If the copies certainly have the same code, the compiled bodies name the
/// first one here.
/// </para>
/// </remarks>
internal sealed class GeneratedNames
{
	/// <summary>
	/// How the decompiler writes the first character of these names if it has to show such a member.
	/// </summary>
	private const string Escaped = "_003C";

	private readonly HashSet<IMetadataMember> pairedInCompiled = new(ReferenceEqualityComparer.Instance);
	private readonly Queue<(MethodDefinition Recovered, MethodDefinition Compiled)> queue = [];

	/// <summary>
	/// The members and their counterparts.
	/// </summary>
	public MemberPairs Pairs { get; } = new();

	/// <summary>
	/// The number of copies of lambda expressions in the compiled scripts.
	/// </summary>
	public int Copies { get; private set; }

	/// <summary>
	/// The methods that use another number of such members than their compiled versions.
	/// </summary>
	public List<string> Unclear { get; } = [];

	/// <param name="recovered">The recovered assemblies.</param>
	/// <param name="compiled">The compiled scripts.</param>
	/// <param name="assemblies">The names of the assemblies with scripts.</param>
	public GeneratedNames(ManagedFolder recovered, ManagedFolder compiled, IReadOnlySet<string> assemblies)
	{
		MemberMap map = new(compiled.Model, Pairs);
		TypeDefinition[] types = [.. recovered.Modules.Where(m => assemblies.Contains(m.Assembly!.Name!)).SelectMany(m => m.GetAllTypes())];
		foreach (MethodDefinition method in types.Where(t => !IsGenerated(t)).SelectMany(t => t.Methods).Where(m => !IsMade(m.Name)))
		{
			try
			{
				if ((map.Find(recovered.Model.GetManagedMethod(method))?.Definition ?? PairWithExplicit(recovered, map, method)) is { } counterpart)
				{
					queue.Enqueue((method, counterpart));
				}
			}
			catch (StubException)
			{
				// The signature has something that the model does not know, such as a function pointer.
			}
		}
		foreach (TypeDefinition type in types.Where(t => !IsGenerated(t)))
		{
			PairBackingFields(recovered, map, type);
			PairEventFields(recovered, map, type);
		}
		while (queue.TryDequeue(out (MethodDefinition Recovered, MethodDefinition Compiled) pair))
		{
			if (pair.Recovered.CilMethodBody is { } a && pair.Compiled.CilMethodBody is { } b)
			{
				Pair(pair.Recovered, a, b);
			}
		}

		// What nothing uses must not get the counterpart of something else by accident.
		foreach (TypeDefinition type in types)
		{
			if (IsMade(type.Name) && !Pairs.Contains(type))
			{
				Pairs.Set(type, null);
			}
			foreach (MethodDefinition method in type.Methods.Where(m => IsMade(m.Name) && !Pairs.Contains(m)))
			{
				Pairs.Set(method, null);
			}
		}
	}

	/// <summary>
	/// Whether a compiler made a type or one of the types around it.
	/// </summary>
	private static bool IsGenerated(TypeDefinition? type)
	{
		return type is not null && (IsMade(type.Name) || IsGenerated(type.DeclaringType));
	}

	private static bool IsMade(IMemberDefinition member)
	{
		return IsMade(member.Name);
	}

	/// <summary>
	/// Whether a member has the attribute of the members that a compiler made.
	/// </summary>
	public static bool IsMarked(IHasCustomAttribute member)
	{
		return member.CustomAttributes.Any(a => a.Constructor?.DeclaringType?.Name == "CompilerGeneratedAttribute");
	}

	/// <summary>
	/// The names of the methods in a body.
	/// </summary>
	private static IEnumerable<string> FindNames(CilMethodBody body, Func<IMethodDescriptor, string?> getName)
	{
		return body.Instructions.Select(i => i.Operand).OfType<IMethodDescriptor>().Select(getName).Where(n => n is not null).Select(n => n!);
	}

	private static bool IsMade(string? name)
	{
		return name is not null && (name.StartsWith('<') || name.StartsWith(Escaped, StringComparison.Ordinal));
	}

	private void Pair(MethodDefinition method, CilMethodBody recovered, CilMethodBody compiled)
	{
		UsedMembers b = Read(compiled, IsMade, IsMade);
		HashSet<string> sameTypes = [.. FindNames(compiled, d => d.DeclaringType?.FullName)];
		HashSet<string> sameMethods = [.. FindNames(compiled, d => $"{d.DeclaringType?.FullName}::{d.Name}")];
		UsedMembers a = Read(recovered,
			t => IsMade(t) || IsMarked(t) && !sameTypes.Contains(t.FullName),
			m => IsMade(m) || IsMarked(m) && m.Semantics is null && !sameMethods.Contains($"{m.DeclaringType?.FullName}::{m.Name}"));
		if (a.Types.Count != b.Types.Count || a.Methods.Count != b.Methods.Count || a.Fields.Count != b.Fields.Count)
		{
			Unclear.Add($"{method.FullName}: {a} instead of {b}");
		}
		foreach ((TypeDefinition type, TypeDefinition counterpart) in Match(a.Types, b.Types, HaveSameKind, t => t.Methods))
		{
			Pair(type, counterpart);
			if (Pairs.TryFind(type, out TypeDefinition? first) && first is not null && first != counterpart && AreCopies(first, counterpart))
			{
				ReplaceCopy(compiled, counterpart, first);
			}
		}
		List<MethodDefinition> rest = [.. b.Methods];
		HashSet<MethodDefinition> known = [];
		foreach ((MethodDefinition used, MethodDefinition counterpart) in Match(a.Methods, b.Methods, (x, y) => x.Parameters.Count == y.Parameters.Count && x.IsStatic == y.IsStatic, m => [m]))
		{
			Pair(used, counterpart);
			rest.Remove(counterpart);
			if (Pairs.TryFind(used, out MethodDefinition? first) && first is not null)
			{
				known.Add(first);
				if (first != counterpart && AreCopies(first, counterpart))
				{
					ReplaceCopy(compiled, counterpart, first);
				}
			}
		}
		foreach (MethodDefinition copy in rest)
		{
			if (known.FirstOrDefault(method => AreCopies(method, copy)) is { } first)
			{
				ReplaceCopy(compiled, copy, first);
			}
		}
		// A field that keeps a delegate belongs to the method of the delegate. All others are in the order of the source.
		foreach ((FieldDefinition used, MethodDefinition lambda) in a.Caches)
		{
			if (Pairs.TryFind(lambda, out MethodDefinition? target) && b.Caches.FirstOrDefault(c => c.Value == target).Key is { } counterpart)
			{
				Pair(used, counterpart);
			}
		}
		FieldDefinition[] others = [.. a.Fields.Where(f => !a.Caches.ContainsKey(f))];
		FieldDefinition[] otherCounterparts = [.. b.Fields.Where(f => !b.Caches.ContainsKey(f))];
		if (others.Length == otherCounterparts.Length)
		{
			foreach ((FieldDefinition used, FieldDefinition counterpart) in others.Zip(otherCounterparts))
			{
				Pair(used, counterpart);
			}
		}
	}

	private void Pair(FieldDefinition field, FieldDefinition counterpart)
	{
		if (HaveSameData(field, counterpart) && !Pairs.Contains(field) && pairedInCompiled.Add(counterpart))
		{
			Pairs.Set(field, counterpart);
		}
	}

	private void Pair(MethodDefinition method, MethodDefinition counterpart)
	{
		if (!Pairs.Contains(method) && pairedInCompiled.Add(counterpart))
		{
			Pairs.Set(method, counterpart);
			queue.Enqueue((method, counterpart));
			if (!IsMade(method.Name))
			{
				ReplaceItself(method, counterpart);
			}
		}
	}

	/// <summary>
	/// A lambda expression can use itself. If an obfuscator has changed its name, the source also has it as a method, and the lambda expression
	/// names that one. If both have the same code, it names itself here.
	/// </summary>
	private static void ReplaceItself(MethodDefinition method, MethodDefinition lambda)
	{
		if (lambda.CilMethodBody is not { } body
			|| lambda.DeclaringType!.Methods.FirstOrDefault(m => m != lambda && m.Name == method.Name && m.Parameters.Count == lambda.Parameters.Count) is not { } copy
			|| !body.Instructions.Any(i => i.Operand == copy)
			|| Describe(copy, []) != Describe(lambda, []))
		{
			return;
		}
		foreach (CilInstruction instruction in body.Instructions.Where(i => i.Operand == copy))
		{
			instruction.Operand = lambda;
		}
	}

	/// <summary>
	/// Pairs the fields of properties that the source cannot show as automatic ones. The decompiler writes them without the characters that
	/// C# does not know.
	/// </summary>
	private void PairBackingFields(ManagedFolder recovered, MemberMap map, TypeDefinition type)
	{
		const string End = ">k__BackingField";
		FieldDefinition[] fields = [.. type.Fields.Where(f => f.Name!.Value.StartsWith('<') && f.Name.Value.EndsWith(End, StringComparison.Ordinal))];
		if (fields.Length == 0 || map.Find(recovered.Model.GetManagedType(type))?.Definition is not { } counterpart)
		{
			return;
		}
		foreach (FieldDefinition field in fields.Where(f => !counterpart.Fields.Any(c => c.Name == f.Name)))
		{
			string property = field.Name!.Value[1..^End.Length];
			FieldDefinition[] candidates = [.. counterpart.Fields.Where(c => c.Name?.Value is { } name && (name == property || name == $"{property}__BackingField" || name == $"_003C{property}_003Ek__BackingField"))];
			if (candidates.Length == 1)
			{
				Pair(field, candidates[0]);
			}
		}
	}

	/// <summary>
	/// Pairs a method with the one that implements an interface in the source, whose name has the interface in it. The methods of an indexer
	/// whose property the linker has removed can only be written like that.
	/// </summary>
	private MethodDefinition? PairWithExplicit(ManagedFolder recovered, MemberMap map, MethodDefinition method)
	{
		if (!method.IsVirtual || map.Find(recovered.Model.GetManagedType(method.DeclaringType!))?.Definition is not { } type)
		{
			return null;
		}
		string end = $".{method.Name}";
		string[] parameters = [.. method.Signature!.ParameterTypes.Select(p => p.FullName)];
		MethodDefinition[] found = [.. type.Methods.Where(m => m.IsVirtual && m.IsPrivate && m.Name!.Value.EndsWith(end, StringComparison.Ordinal) && m.Signature!.ParameterTypes.Select(p => p.FullName).SequenceEqual(parameters))];
		if (found is not [MethodDefinition only] || !pairedInCompiled.Add(only))
		{
			return null;
		}
		Pairs.Set(method, only);
		return only;
	}

	/// <summary>
	/// Pairs the fields of events that the source cannot show as automatic ones. The field has the name of the event, which C# does not allow
	/// then, so the decompiler writes <c>m_</c> before it.
	/// </summary>
	private void PairEventFields(ManagedFolder recovered, MemberMap map, TypeDefinition type)
	{
		FieldDefinition[] fields = [.. type.Fields.Where(f => type.Events.Any(e => e.Name == f.Name))];
		if (fields.Length == 0 || map.Find(recovered.Model.GetManagedType(type))?.Definition is not { } counterpart)
		{
			return;
		}
		foreach (FieldDefinition field in fields.Where(f => !counterpart.Fields.Any(c => c.Name == f.Name)))
		{
			if (counterpart.Fields.FirstOrDefault(c => c.Name == $"m_{field.Name}") is { } other)
			{
				Pair(field, other);
			}
		}
	}

	/// <summary>
	/// Pairs the elements of two lists that are most like each other. Among equals, the order decides.
	/// </summary>
	private static List<(T, T)> Match<T>(List<T> recovered, List<T> compiled, Func<T, T, bool> isPossible, Func<T, IEnumerable<MethodDefinition>> getMethods) where T : class
	{
		if (recovered.Count == 1 && compiled.Count == 1)
		{
			return isPossible.Invoke(recovered[0], compiled[0]) ? [(recovered[0], compiled[0])] : [];
		}
		List<string>[] a = [.. recovered.Select(r => Describe(getMethods.Invoke(r)))];
		List<string>[] b = [.. compiled.Select(c => Describe(getMethods.Invoke(c)))];
		List<(double Likeness, int Distance, int First, int Second)> pairs = [];
		for (int i = 0; i < a.Length; i++)
		{
			for (int j = 0; j < b.Length; j++)
			{
				if (isPossible.Invoke(recovered[i], compiled[j]))
				{
					pairs.Add((GetLikeness(a[i], b[j]), int.Abs(i - j), i, j));
				}
			}
		}
		List<(T, T)> result = [];
		HashSet<int> usedFirst = [];
		HashSet<int> usedSecond = [];
		foreach ((_, _, int first, int second) in pairs.OrderByDescending(p => p.Likeness).ThenBy(p => p.Distance).ThenBy(p => p.First))
		{
			if (!usedFirst.Contains(first) && !usedSecond.Contains(second))
			{
				usedFirst.Add(first);
				usedSecond.Add(second);
				result.Add((recovered[first], compiled[second]));
			}
		}
		return result;
	}

	/// <summary>
	/// The names and constants in some methods, without those that a compiler makes.
	/// </summary>
	private static List<string> Describe(IEnumerable<MethodDefinition> methods)
	{
		List<string> result = [];
		foreach (CilInstruction instruction in methods.Where(m => m.CilMethodBody is not null).SelectMany(m => m.CilMethodBody!.Instructions))
		{
			string? text = instruction.IsLdcI4() ? instruction.GetLdcI4Constant().ToString() : instruction.Operand switch
			{
				IMemberDescriptor member => member.Name is { } name && !name.StartsWith('<') ? name : null,
				string or float or double or long => instruction.Operand.ToString(),
				_ => null,
			};
			if (text is not null)
			{
				result.Add(text);
			}
		}
		return result;
	}

	/// <summary>
	/// The part of two lists that both have, from 0 to 1.
	/// </summary>
	private static double GetLikeness(List<string> a, List<string> b)
	{
		if (a.Count + b.Count == 0)
		{
			return 1;
		}
		Dictionary<string, int> rest = b.GroupBy(t => t, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
		int both = 0;
		foreach (string text in a)
		{
			if (rest.TryGetValue(text, out int count) && count > 0)
			{
				rest[text] = count - 1;
				both++;
			}
		}
		return 2.0 * both / (a.Count + b.Count);
	}

	/// <summary>
	/// Whether two types can be the same thing: the class of an iterator is never one for the variables of a lambda expression, and one
	/// without variables, which has its only object in a static field, is another one again.
	/// </summary>
	private static bool HaveSameKind(TypeDefinition a, TypeDefinition b)
	{
		return a.GenericParameters.Count == b.GenericParameters.Count && a.IsValueType == b.IsValueType && a.Methods.Any(m => m.Name == "MoveNext") == b.Methods.Any(m => m.Name == "MoveNext")
			&& a.Fields.Any(IsOnlyObject) == b.Fields.Any(IsOnlyObject);

		static bool IsOnlyObject(FieldDefinition field)
		{
			return field.IsStatic && field.Signature!.FieldType.GetUnderlyingTypeDefOrRef() == field.DeclaringType;
		}
	}

	private void Pair(TypeDefinition type, TypeDefinition counterpart)
	{
		if (Pairs.Contains(type) || !pairedInCompiled.Add(counterpart))
		{
			return;
		}
		Pairs.Set(type, counterpart);
		foreach (MethodDefinition method in type.Methods.Where(m => !IsMade(m.Name)))
		{
			MethodDefinition[] candidates = [.. counterpart.Methods.Where(m => m.Name == method.Name && m.Parameters.Count == method.Parameters.Count)];
			if (candidates.Length == 1)
			{
				queue.Enqueue((method, candidates[0]));
			}
		}

		// Variables have the names of the source, but the ones that the compiler added have numbers.
		FieldDefinition[] rest = [.. type.Fields.Where(f => !f.IsStatic && !counterpart.Fields.Any(c => c.Name == f.Name))];
		FieldDefinition[] others = [.. counterpart.Fields.Where(c => !c.IsStatic && !type.Fields.Any(f => f.Name == c.Name))];
		if (rest.Length == others.Length)
		{
			foreach ((FieldDefinition field, FieldDefinition other) in rest.Zip(others))
			{
				Pairs.Set(field, other);
			}
		}
	}

	/// <summary>
	/// Whether two classes that the compiler made have the same members with the same code.
	/// </summary>
	private static bool AreCopies(TypeDefinition a, TypeDefinition b)
	{
		return a.DeclaringType == b.DeclaringType
			&& a.Fields.Count == b.Fields.Count
			&& a.Methods.Count == b.Methods.Count
			&& a.Fields.Zip(b.Fields).All(f => f.First.Name == f.Second.Name && f.First.Signature!.FieldType.FullName == f.Second.Signature!.FieldType.FullName)
			&& a.Methods.Zip(b.Methods).All(m => Describe(m.First, GetNames(a)) == Describe(m.Second, GetNames(b)));

		static List<string> GetNames(TypeDefinition type)
		{
			return [type.FullName, .. type.Methods.Where(m => IsMade(m.Name)).Select(m => m.Name!.Value)];
		}
	}

	/// <summary>
	/// Whether two lambda expressions certainly have the same code and see the same variables.
	/// </summary>
	private static bool AreCopies(MethodDefinition a, MethodDefinition b)
	{
		return a.DeclaringType == b.DeclaringType && Describe(a, []) == Describe(b, []);
	}

	/// <summary>
	/// Lets a compiled body use one lambda expression in place of its copy.
	/// </summary>
	private void ReplaceCopy(CilMethodBody body, MethodDefinition copy, MethodDefinition first)
	{
		Copies++;
		foreach (CilInstruction instruction in body.Instructions.Where(i => i.Operand == copy))
		{
			instruction.Operand = first;
		}
	}

	/// <summary>
	/// The signature and the code of a method.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="hidden">The names to leave out, because only their position counts.</param>
	private static string Describe(MethodDefinition method, List<string> hidden)
	{
		string text = $"{method.Signature} {(method.CilMethodBody is not { } body ? "" : string.Join('\n', body.LocalVariables.Select(l => l.VariableType.FullName).Concat(body.Instructions.Select(i => i.ToString()))))} {method.CilMethodBody?.ExceptionHandlers.Count}";
		for (int i = 0; i < hidden.Count; i++)
		{
			text = text.Replace(hidden[i], $"#{i}", StringComparison.Ordinal);
		}
		return text;
	}

	/// <summary>
	/// Lets a compiled body use one class in place of its copy.
	/// </summary>
	private void ReplaceCopy(CilMethodBody body, TypeDefinition copy, TypeDefinition first)
	{
		if (copy.GenericParameters.Count > 0 || body.LocalVariables.Any(l => l.VariableType is not TypeDefOrRefSignature && l.VariableType.FullName.Contains(copy.FullName, StringComparison.Ordinal)))
		{
			return;
		}
		Copies++;
		foreach (CilInstruction instruction in body.Instructions)
		{
			instruction.Operand = instruction.Operand switch
			{
				MethodDefinition method when method.DeclaringType == copy => first.Methods[copy.Methods.IndexOf(method)],
				FieldDefinition field when field.DeclaringType == copy => first.Fields[copy.Fields.IndexOf(field)],
				TypeDefinition type when type == copy => first,
				_ => instruction.Operand,
			};
		}
		foreach (CilLocalVariable local in body.LocalVariables.Where(l => l.VariableType is TypeDefOrRefSignature { Type: TypeDefinition type } && type == copy))
		{
			local.VariableType = first.ToTypeSignature(false);
		}
	}

	/// <summary>
	/// The contents of an array in the source are the data of a field, which no instruction shows.
	/// </summary>
	private static bool HaveSameData(FieldDefinition a, FieldDefinition b)
	{
		return a.FieldRva is null && b.FieldRva is null
			|| a.FieldRva is IReadableSegment first && b.FieldRva is IReadableSegment second && first.ToArray().AsSpan().SequenceEqual(second.ToArray());
	}

	/// <summary>
	/// The members made by a compiler that a body names, each once and in the order of their first use.
	/// </summary>
	private static UsedMembers Read(CilMethodBody body, Predicate<TypeDefinition> isMadeType, Predicate<MethodDefinition> isMadeMethod)
	{
		UsedMembers result = new([], [], [], []);
		MethodDefinition? lambda = null;
		foreach (CilInstruction instruction in body.Instructions)
		{
			switch (instruction.Operand)
			{
				case IMethodDescriptor method when method.TryResolve(body.Owner?.DeclaringModule?.RuntimeContext, out MethodDefinition? definition):
					AddType(definition.DeclaringType);
					lambda = instruction.OpCode.Code is CilCode.Ldftn ? definition : lambda;
					if (isMadeMethod.Invoke(definition) && !result.Methods.Contains(definition))
					{
						result.Methods.Add(definition);
					}
					break;
				case IFieldDescriptor field when field.TryResolve(body.Owner?.DeclaringModule?.RuntimeContext, out FieldDefinition? definition):
					AddType(definition.DeclaringType);
					bool isMade = IsMade(definition.Name) && definition.IsStatic | !IsGenerated(definition.DeclaringType) || definition.IsStatic && isMadeType.Invoke(definition.DeclaringType!);
					if (isMade && !result.Fields.Contains(definition))
					{
						result.Fields.Add(definition);
					}
					if (isMade && instruction.OpCode.Code is CilCode.Stsfld && lambda is not null)
					{
						result.Caches.TryAdd(definition, lambda);
						lambda = null;
					}
					break;
			}
		}
		return result;

		void AddType(TypeDefinition? type)
		{
			if (type is not null && isMadeType.Invoke(type) && !result.Types.Contains(type))
			{
				result.Types.Add(type);
			}
		}
	}

	/// <param name="Caches">The fields that keep a delegate, each with the method of the delegate.</param>
	private sealed record UsedMembers(List<TypeDefinition> Types, List<MethodDefinition> Methods, List<FieldDefinition> Fields, Dictionary<FieldDefinition, MethodDefinition> Caches)
	{
		public override string ToString()
		{
			return $"{Types.Count} types, {Methods.Count} methods, {Fields.Count} fields";
		}
	}
}
