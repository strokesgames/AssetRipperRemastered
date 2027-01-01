using AsmResolver.DotNet;
using AssetRipper.CIL;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.SerializationLogic;

namespace AssetRipper.Processing.Assemblies;

/// <summary>
/// This processor makes (nearly) all types, methods, and fields public in the assembly.
/// It handles edge cases like determing if something should be publicized and
/// adding [NonSerialized] to newly public instance fields.
/// </summary>
public sealed class SafeAssemblyPublicizingProcessor : IAssetProcessor
{
	public void Process(GameData gameData) => Process(gameData.AssemblyManager);
	private static void Process(IAssemblyManager manager)
	{
		manager.ClearStreamCache();

		manager.ForEachModule(module =>
		{
			foreach (TypeDefinition type in module.GetAllTypes())
			{
				if (type.IsModuleType)
				{
					continue;
				}

				SetPublic(type);

				// Properties and events are technically always public. It's only their associated methods that might not be public.

				foreach (MethodDefinition method in type.Methods)
				{
					if (method.IsStaticConstructor())
					{
						continue;
					}
					if (method.Name == "Finalize" && method.IsVirtual && method.IsFamily && method.DeclaringType!.MethodImplementations.Any(i => i.Body == method))
					{
						// Finalizers should not be modified.
						continue;
					}
					if (method.DeclaringType!.MethodImplementations.Any(i => i.Body == method))
					{
						// Explicit interface implementations should not be modified.
						continue;
					}
					method.IsPublic = true;
				}

				foreach (FieldDefinition field in type.Fields)
				{
					if (field.IsCompilerGenerated())
					{
						// Backing fields should not be modified.
						continue;
					}
					if (field.IsPublic)
					{
						// Already public.
						continue;
					}

					bool hadSerializableVisibility = FieldSerializer.HasSerializableVisibility(field);

					field.IsPublic = true;

					if (field.IsStatic)
					{
						// Static fields aren't serializable.
						continue;
					}

					if (!hadSerializableVisibility)
					{
						// Need to add [NonSerialized] to prevent Unity from serializing this field now that it's public.
						// Compilers turn that attribute into this flag, and the flag is all that Unity and the field serializer look at.
						field.IsNotSerialized = true;
					}
				}
			}
		});
	}

	private static void SetPublic(TypeDefinition type)
	{
		if (type.IsNested)
		{
			type.IsNestedPublic = true;
		}
		else
		{
			type.IsPublic = true;
		}
	}
}
