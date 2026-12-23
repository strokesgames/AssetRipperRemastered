using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// Puts a method body from one build of an assembly into another build of the same assembly.
/// </summary>
/// <param name="target">The module that gets the bodies.</param>
internal sealed class BodyTransplanter(ModuleDefinition target)
{
	private readonly CounterpartImporter importer = new(target);

	/// <summary>
	/// Replaces the body of a method.
	/// </summary>
	/// <param name="method">A method of the target module.</param>
	/// <param name="body">The body of the same method in the other build. It stays as it is.</param>
	public void Replace(MethodDefinition method, CilMethodBody body)
	{
		CilMethodBody copy = new();
		method.CilMethodBody = copy;
		copy.InitializeLocals = true;
		copy.ComputeMaxStackOnBuild = false;
		foreach (CilLocalVariable local in body.LocalVariables)
		{
			copy.LocalVariables.Add(new CilLocalVariable(importer.ImportTypeSignature(local.VariableType)));
		}
		// Two instructions that look the same are equal, but a label means only one of them.
		Dictionary<CilInstruction, CilInstruction> copies = new(ReferenceEqualityComparer.Instance);
		foreach (CilInstruction instruction in body.Instructions)
		{
			CilInstruction clone = new(instruction.OpCode, instruction.Operand);
			copies.Add(instruction, clone);
			copy.Instructions.Add(clone);
		}
		body.Instructions.CalculateOffsets();
		foreach (CilInstruction instruction in copy.Instructions)
		{
			instruction.Operand = instruction.Operand switch
			{
				ICilLabel label => FindLabel(label),
				IEnumerable<ICilLabel> labels => labels.Select(FindLabel).ToList(),
				CilLocalVariable local => copy.LocalVariables[local.Index],
				Parameter parameter => parameter.Index < 0 ? method.Parameters.ThisParameter! : method.Parameters[parameter.Index],
				_ => MemberReferences.Import(importer, instruction.Operand),
			};
		}

		foreach (CilExceptionHandler handler in body.ExceptionHandlers)
		{
			CilExceptionHandler clone = new();
			clone.HandlerType = handler.HandlerType;
			clone.ExceptionType = handler.ExceptionType is { } type ? (ITypeDefOrRef)MemberReferences.Import(importer, type)! : null;
			clone.TryStart = FindBorder(handler.TryStart);
			clone.TryEnd = FindBorder(handler.TryEnd);
			clone.HandlerStart = FindBorder(handler.HandlerStart);
			clone.HandlerEnd = FindBorder(handler.HandlerEnd);
			clone.FilterStart = FindBorder(handler.FilterStart);
			copy.ExceptionHandlers.Add(clone);
		}

		copy.Instructions.CalculateOffsets();
		copy.MaxStack = (ushort)copy.ComputeMaxStack();

		ICilLabel FindLabel(ICilLabel label)
		{
			return copies[body.Instructions.GetByOffset(label.Offset)!].CreateLabel();
		}

		// A block can end with the body.
		ICilLabel? FindBorder(ICilLabel? label)
		{
			return label is null ? null : body.Instructions.GetByOffset(label.Offset) is { } instruction ? copies[instruction].CreateLabel() : copy.Instructions.EndLabel;
		}
	}

	/// <summary>
	/// Refers to the members of the other build by the names that they have in this one.
	/// </summary>
	private sealed class CounterpartImporter : ReferenceImporter
	{
		private readonly Dictionary<string, TypeDefinition> types;

		public CounterpartImporter(ModuleDefinition module) : base(module)
		{
			types = module.GetAllTypes().ToDictionary(t => t.FullName, StringComparer.Ordinal);
		}

		protected override ITypeDefOrRef ImportType(TypeDefinition type)
		{
			// The compiler can need a type of its own that it did not need the first time, or give it another number.
			return Find(type) ?? (type.DeclaringModule?.Assembly?.Name == TargetModule.Assembly!.Name
				? throw new InvalidOperationException($"No counterpart of {type.FullName}.")
				: base.ImportType(type));
		}

		protected override ITypeDefOrRef ImportType(TypeReference type)
		{
			return Find(type) ?? base.ImportType(type);
		}

		public override IMethodDefOrRef ImportMethod(IMethodDefOrRef method)
		{
			// The metadata of IL2CPP has no custom modifiers, but a reference to a method needs them.
			if (method.DeclaringType is { } owner && ImportType(owner) is { } imported && FindOwner(imported) is { } definition)
			{
				MethodDefinition[] candidates = [.. definition.Methods.Where(m => m.Name == method.Name && Matches(m, method))];
				if (candidates.Length == 1)
				{
					return imported is TypeSpecification ? new MemberReference(imported, candidates[0].Name, candidates[0].Signature) : candidates[0];
				}
				throw new InvalidOperationException($"{candidates.Length} counterparts of {method.FullName}");
			}
			return base.ImportMethod(method);
		}

		public override IFieldDescriptor ImportField(IFieldDescriptor field)
		{
			if (field is { DeclaringType: { } owner, Name: { } name, Signature: { } signature } && FindOwner(ImportType(owner.ToTypeDefOrRef())) is { } definition
				&& SourceNames.IsStateMachine(definition) && !definition.Fields.Any(f => f.Name == name))
			{
				// Another compiler keeps the variables of an iterator in other fields.
				definition.Fields.Add(new FieldDefinition(name, FieldAttributes.Public, new FieldSignature(ImportTypeSignature(signature.FieldType))));
			}
			return base.ImportField(field);
		}

		private static bool Matches(MethodDefinition candidate, IMethodDefOrRef method)
		{
			MethodSignature signature = candidate.Signature!;
			MethodSignature other = method.Signature!;
			return signature.HasThis == other.HasThis
				&& signature.GenericParameterCount == other.GenericParameterCount
				&& signature.ParameterTypes.Count == other.ParameterTypes.Count
				&& Describe(signature.ReturnType) == Describe(other.ReturnType)
				&& signature.ParameterTypes.Select(Describe).SequenceEqual(other.ParameterTypes.Select(Describe));
		}

		private static string Describe(TypeSignature type)
		{
			return type is CustomModifierTypeSignature modifier ? Describe(modifier.BaseType) : type.FullName;
		}

		private TypeDefinition? FindOwner(ITypeDefOrRef type)
		{
			return type switch
			{
				TypeDefinition definition => definition,
				TypeSpecification { Signature: GenericInstanceTypeSignature { GenericType: TypeDefinition definition } } => definition,
				_ => null,
			};
		}

		private TypeDefinition? Find(ITypeDefOrRef type)
		{
			return type.Scope?.GetAssembly()?.Name == TargetModule.Assembly!.Name && types.TryGetValue(type.FullName, out TypeDefinition? found) ? found : null;
		}
	}
}
