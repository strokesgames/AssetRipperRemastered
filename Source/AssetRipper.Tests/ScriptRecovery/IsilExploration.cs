using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Primitives;
using Cpp2IL.Core.Model.Contexts;
using System.Runtime.CompilerServices;
using System.Text;
using Cpp2IlApi = Cpp2IL.Core.Cpp2IlApi;

namespace AssetRipper.Tests.ScriptRecovery;

/// <summary>
/// Dumps Cpp2IL's analysis of an IL2CPP game's methods, to design and check the Level 3 method recovery.
/// </summary>
internal class IsilExploration
{
	[Test]
	[Explicit("Needs an IL2CPP binary and metadata. Set ASSETRIPPER_ISIL_INPUT to a folder with libil2cpp.so and global-metadata.dat, ASSETRIPPER_ISIL_VERSION and ASSETRIPPER_ISIL_OUTPUT.")]
	public void DumpIsil()
	{
		string? input = Environment.GetEnvironmentVariable("ASSETRIPPER_ISIL_INPUT");
		string? version = Environment.GetEnvironmentVariable("ASSETRIPPER_ISIL_VERSION");
		string? output = Environment.GetEnvironmentVariable("ASSETRIPPER_ISIL_OUTPUT");
		Assume.That(input, Is.Not.Null.And.Not.Empty);
		Assume.That(version, Is.Not.Null.And.Not.Empty);
		Assume.That(output, Is.Not.Null.And.Not.Empty);

		RuntimeHelpers.RunClassConstructor(typeof(IL2CppManager).TypeHandle);
		Cpp2IlApi.InitializeLibCpp2Il(Path.Combine(input!, "libil2cpp.so"), Path.Combine(input!, "global-metadata.dat"), UnityVersion.Parse(version!), false);
		ApplicationAnalysisContext app = Cpp2IlApi.CurrentAppContext!;

		StringBuilder builder = new();
		foreach (AssemblyAnalysisContext assembly in app.Assemblies)
		{
			string name = assembly.Definition?.AssemblyName?.Name ?? "";
			if (!Export.UnityProjects.ScriptRecovery.Level3.Level3OutputFormat.IsGameAssembly(name))
			{
				continue;
			}
			foreach (TypeAnalysisContext type in assembly.Types)
			{
				foreach (MethodAnalysisContext method in type.Methods)
				{
					builder.AppendLine($"== {name} {type.FullName}::{method.Name} static={method.IsStatic} returns={method.ReturnType} bytes={method.RawBytes.Length}");
					try
					{
						method.Analyze();
						foreach (var instruction in method.ConvertedIsil ?? [])
						{
							builder.AppendLine("    " + instruction);
							if (Environment.GetEnvironmentVariable("ASSETRIPPER_ISIL_TYPES") is not null)
							{
								builder.AppendLine($"      opcode {instruction.OpCode} ({instruction.OpCode.GetType().FullName}) instr {instruction.GetType().FullName}");
								foreach (object? operand in instruction.Operands)
								{
									string members = operand is null ? "" : string.Join(", ", operand.GetType().GetProperties().Select(p => $"{p.Name}:{p.PropertyType.Name}").Concat(operand.GetType().GetFields().Select(f => $"{f.Name}:{f.FieldType.Name}")));
									builder.AppendLine($"      operand {operand?.GetType().FullName} [{members}]");
								}
							}
						}
						foreach (var warning in method.AnalysisWarnings ?? [])
						{
							builder.AppendLine("    WARN " + warning);
						}
					}
					catch (Exception ex)
					{
						builder.AppendLine("    EXC " + ex.GetType().Name + ": " + ex.Message.Split('\n')[0]);
					}
					finally
					{
						method.ReleaseAnalysisData();
					}
				}
			}
		}
		File.WriteAllText(output!, builder.ToString());
	}
}
