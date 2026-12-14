using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using System.Text;
using System.Text.RegularExpressions;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Packages;

/// <summary>
/// Finds the versions that a package assembly declares about itself, such as the Input System's kAssemblyVersion constant.
/// </summary>
/// <remarks>
/// Constants are kept in metadata, so they are available for both Mono and IL2CPP games.
/// Static read-only fields are only found in Mono games, where the static constructor's IL is available.
/// Only fields with "version" in their name and values shaped like package versions are considered.
/// </remarks>
public static partial class PackageVersionProbe
{
	public static IReadOnlyCollection<string> FindDeclaredVersions(AssemblyDefinition assembly)
	{
		SortedSet<string> versions = new(StringComparer.Ordinal);
		foreach (ModuleDefinition module in assembly.Modules)
		{
			foreach (TypeDefinition type in module.GetAllTypes())
			{
				foreach (FieldDefinition field in type.Fields)
				{
					if (field.IsLiteral
						&& field.Constant is { Type: ElementType.String, Value: { } value }
						&& IsVersionName(field.Name)
						&& Encoding.Unicode.GetString(value.Data) is { } text
						&& IsPackageVersion(text))
					{
						versions.Add(text);
					}
				}
				if (type.GetStaticConstructor() is { CilMethodBody: { } body })
				{
					var instructions = body.Instructions;
					for (int i = 0; i + 1 < instructions.Count; i++)
					{
						if (instructions[i].OpCode.Code == CilCode.Ldstr
							&& instructions[i].Operand is string text
							&& instructions[i + 1].OpCode.Code == CilCode.Stsfld
							&& instructions[i + 1].Operand is IFieldDescriptor field
							&& IsVersionName(field.Name)
							&& IsPackageVersion(text))
						{
							versions.Add(text);
						}
					}
				}
			}
		}
		return versions;
	}

	private static bool IsVersionName(AsmResolver.Utf8String? name)
	{
		return name is not null && name.Value.Contains("version", StringComparison.OrdinalIgnoreCase);
	}

	internal static bool IsPackageVersion(string text) => PackageVersionRegex().IsMatch(text);

	[GeneratedRegex(@"^\d{1,3}\.\d{1,3}\.\d{1,4}(?:-[0-9A-Za-z.]+)?$")]
	private static partial Regex PackageVersionRegex();
}
