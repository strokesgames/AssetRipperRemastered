using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Primitives;
using System.Runtime.CompilerServices;
using System.Text;
using Cpp2IlApi = Cpp2IL.Core.Cpp2IlApi;

namespace AssetRipper.Export.Tests.ScriptRecovery;

/// <summary>
/// Compares the method bodies Level 3 recovers from an IL2CPP build with the original IL of a Mono build of the same project.
/// </summary>
internal class Level3Validation
{
	/// <summary>
	/// The inputs the test needs, reported when it is skipped.
	/// </summary>
	private const string Requirements = "Needs IL2CPP and Mono builds of the same project. Set ASSETRIPPER_ISIL_INPUT (folder with libil2cpp.so and global-metadata.dat), ASSETRIPPER_ISIL_VERSION, ASSETRIPPER_MONO_MANAGED and ASSETRIPPER_ISIL_OUTPUT.";

	[Test]
	[Explicit]
	// Cpp2IlApi keeps the loaded game in static state, so this does not run alongside IsilExploration.
	[NotInParallel(nameof(Cpp2IlApi))]
	public async Task RecoveredBodiesMatchTheMonoBuild()
	{
		string? input = Environment.GetEnvironmentVariable("ASSETRIPPER_ISIL_INPUT");
		string? version = Environment.GetEnvironmentVariable("ASSETRIPPER_ISIL_VERSION");
		string? managed = Environment.GetEnvironmentVariable("ASSETRIPPER_MONO_MANAGED");
		string? output = Environment.GetEnvironmentVariable("ASSETRIPPER_ISIL_OUTPUT");
		Skip.Unless(!string.IsNullOrEmpty(input), Requirements);
		Skip.Unless(!string.IsNullOrEmpty(version), Requirements);
		Skip.Unless(!string.IsNullOrEmpty(managed), Requirements);
		Skip.Unless(!string.IsNullOrEmpty(output), Requirements);

		RuntimeHelpers.RunClassConstructor(typeof(IL2CppManager).TypeHandle);
		Cpp2IlApi.InitializeLibCpp2Il(Path.Combine(input!, "libil2cpp.so"), Path.Combine(input!, "global-metadata.dat"), UnityVersion.Parse(version!), false);
		List<AssemblyDefinition> assemblies = new Level3OutputFormat().BuildAssemblies(Cpp2IlApi.CurrentAppContext!);
		Level3RecoveryReport report = Level3OutputFormat.GetReport(assemblies)!;

		StringBuilder details = new();
		Dictionary<string, (int Identical, int Different, int NotInMono)> byPattern = new(StringComparer.Ordinal);
		int stubbedButSimple = 0;
		foreach (AssemblyDefinition assembly in assemblies.Where(a => Level3OutputFormat.IsGameAssembly(a.Name)).OrderBy(a => a.Name?.Value, StringComparer.Ordinal))
		{
			string monoPath = Path.Combine(managed!, assembly.Name + ".dll");
			if (!File.Exists(monoPath))
			{
				continue;
			}
			ModuleDefinition mono = ModuleDefinition.FromFile(monoPath);
			Dictionary<string, TypeDefinition> monoTypes = mono.GetAllTypes().ToDictionary(t => t.FullName, StringComparer.Ordinal);
			foreach (TypeDefinition type in assembly.Modules.SelectMany(m => m.GetAllTypes()).OrderBy(t => t.FullName, StringComparer.Ordinal))
			{
				monoTypes.TryGetValue(type.FullName, out TypeDefinition? monoType);
				foreach (MethodDefinition method in type.Methods)
				{
					MethodDefinition? monoMethod = monoType?.Methods.FirstOrDefault(m => m.Name == method.Name && Signature(m) == Signature(method));
					bool recovered = Level3OutputFormat.TryGetRecoveredBody(method, out Level3OutputFormat.RecoveredBody? body);
					if (!recovered)
					{
						if (monoMethod?.CilMethodBody is { } monoBody && Normalize(monoBody).Count <= 3 && method.CilMethodBody is not null)
						{
							stubbedButSimple++;
							details.AppendLine($"STUBBED SIMPLE {method.FullName}: {string.Join(" ; ", Normalize(monoBody))}");
						}
						continue;
					}
					(int identical, int different, int notInMono) = byPattern.GetValueOrDefault(body!.Pattern);
					if (monoMethod?.CilMethodBody is null)
					{
						byPattern[body.Pattern] = (identical, different, notInMono + 1);
						details.AppendLine($"NOT IN MONO {method.FullName}");
						continue;
					}
					List<string> expected = Normalize(monoMethod.CilMethodBody);
					List<string> actual = Normalize(method.CilMethodBody!);
					if (expected.SequenceEqual(actual))
					{
						byPattern[body.Pattern] = (identical + 1, different, notInMono);
					}
					else
					{
						byPattern[body.Pattern] = (identical, different + 1, notInMono);
						details.AppendLine($"DIFFERENT [{body.Pattern}] {method.FullName}");
						details.AppendLine($"    mono:      {string.Join(" ; ", expected)}");
						details.AppendLine($"    recovered: {string.Join(" ; ", actual)}");
					}
				}
			}
		}

		StringBuilder summary = new();
		summary.AppendLine($"Unity {version}: {string.Join(", ", report.MethodsByConfidence.Select(p => $"{p.Key} {p.Value}"))}");
		foreach ((string pattern, (int identical, int different, int notInMono)) in byPattern.OrderBy(p => p.Key, StringComparer.Ordinal))
		{
			summary.AppendLine($"  {pattern}: identical {identical}, different {different}, not in Mono build {notInMono}");
		}
		summary.AppendLine($"  stubs whose Mono body has at most 3 instructions: {stubbedButSimple}");
		foreach ((string reason, int count) in report.StubsByReason.OrderByDescending(p => p.Value))
		{
			summary.AppendLine($"  stub reason: {reason}: {count}");
		}
		foreach ((string method, string reason) in report.RejectedMethods.Where(m => m.Method.Contains("Level3Torture", StringComparison.Ordinal)))
		{
			details.AppendLine($"TORTURE STUB {method}: {reason}");
		}
		foreach ((string method, string pattern, RecoveryConfidence confidence) in report.RecoveredMethods.Where(m => m.Method.Contains("Level3Torture", StringComparison.Ordinal)))
		{
			details.AppendLine($"TORTURE RECOVERED {method}: {pattern} ({confidence})");
		}
		File.WriteAllText(output!, summary + Environment.NewLine + details);
		TestContext.Current?.Output.WriteLine(summary.ToString());
		await Assert.That(byPattern.Values.Sum(v => v.Different)).IsZero().Because("Recovered bodies that differ from the original IL");
	}

	private static string Signature(MethodDefinition method)
	{
		return string.Join(",", method.Signature!.ParameterTypes.Select(p => p.FullName)) + "->" + method.Signature.ReturnType.FullName;
	}

	/// <summary>
	/// IL without nops, with macro forms expanded, and with members named by full name.
	/// </summary>
	private static List<string> Normalize(CilMethodBody body)
	{
		List<string> result = [];
		CilInstructionCollection instructions = body.Instructions;
		instructions.ExpandMacros();
		try
		{
			foreach (CilInstruction instruction in instructions)
			{
				if (instruction.OpCode.Code == CilCode.Nop)
				{
					continue;
				}
				string operand = instruction.Operand switch
				{
					null => "",
					IFieldDescriptor field => $"{field.DeclaringType?.FullName}::{field.Name}",
					IMethodDescriptor method => $"{method.DeclaringType?.FullName}::{method.Name}",
					Parameter parameter => parameter.MethodSignatureIndex.ToString(),
					float single => single.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
					_ => Convert.ToString(instruction.Operand, System.Globalization.CultureInfo.InvariantCulture) ?? "",
				};
				result.Add(operand.Length == 0 ? instruction.OpCode.Mnemonic : $"{instruction.OpCode.Mnemonic} {operand}");
			}
		}
		finally
		{
			instructions.OptimizeMacros();
		}
		return result;
	}
}
