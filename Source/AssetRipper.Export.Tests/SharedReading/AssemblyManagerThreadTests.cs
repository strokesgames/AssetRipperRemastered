using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Primitives;
using AssetRipper.SerializationLogic;
using AssetRipper.SourceGenerated.Extensions;

namespace AssetRipper.Export.Tests.SharedReading;

/// <summary>
/// The assembly manager of a loaded game, which an export and several pages can use at the same time.
/// </summary>
internal class AssemblyManagerThreadTests
{
	private const string AssemblyName = "Shops";

	/// <remarks>
	/// Without a lock, both threads add the assembly, and the second one throws.
	/// </remarks>
	[Test]
	public async Task TwoThreadsLoadAnAssemblyOnce()
	{
		byte[] file = CreateAssemblyFile();
		SecondThread? thread = null;
		int count = 0;
		bool isFoundBySecond = false;
		BaseManager? manager = null;
		manager = new ScriptManager(name =>
		{
			if (Interlocked.Increment(ref count) == 1)
			{
				thread = SecondThread.Interrupt(() => isFoundBySecond = manager!.IsPresent(new ScriptIdentifier(AssemblyName, "", "Shop")));
			}
			manager!.Read(new MemoryStream(file), $"{name}.dll");
		});

		bool isFound = manager.IsPresent(new ScriptIdentifier(AssemblyName, "", "Shop"));
		Exception? exception = thread!.Finish();

		using (Assert.Multiple())
		{
			await Assert.That(exception).IsNull();
			await Assert.That(isFound).IsTrue();
			await Assert.That(isFoundBySecond).IsTrue();
			await Assert.That(count).IsEqualTo(1);
		}
	}

	[Test]
	public async Task TwoThreadsWriteAnAssemblyOnce()
	{
		ScriptManager manager = new(_ => { });
		InterruptedAssembly assembly = new();
		manager.Add(assembly);
		Stream? second = null;
		SecondThread? thread = null;
		assembly.Interruption = () => thread = SecondThread.Interrupt(() => second = manager.GetStreamForAssembly(assembly));

		Stream first = manager.GetStreamForAssembly(assembly);
		Exception? exception = thread!.Finish();

		using (Assert.Multiple())
		{
			await Assert.That(exception).IsNull();
			await Assert.That(first.Length).IsGreaterThan(0);
			await Assert.That(second).IsSameReferenceAs(first);
		}
	}

	/// <summary>
	/// Everything that changes or goes through the assemblies and their streams has to wait for each other.
	/// </summary>
	[Test]
	[Arguments(nameof(BaseManager.ClearStreamCache))]
	[Arguments(nameof(BaseManager.GetAssemblies))]
	[Arguments(nameof(BaseManager.IsPresent))]
	[Arguments(nameof(BaseManager.TryGetSerializableType))]
	public async Task NobodyComesInBetween(string method)
	{
		ScriptManager manager = new(_ => { });
		InterruptedAssembly assembly = new();
		manager.Add(assembly);
		ScriptIdentifier script = new("Missing", "", "Shop");
		SecondThread? thread = null;
		bool isOverTooEarly = false;
		assembly.Interruption = () =>
		{
			thread = SecondThread.Interrupt(() =>
			{
				switch (method)
				{
					case nameof(BaseManager.ClearStreamCache):
						manager.ClearStreamCache();
						break;
					case nameof(BaseManager.GetAssemblies):
						manager.GetAssemblies();
						break;
					case nameof(BaseManager.IsPresent):
						manager.IsPresent(script);
						break;
					default:
						manager.TryGetSerializableType(script, UnityVersion.V_2022, out _, out _);
						break;
				}
			});
			isOverTooEarly = thread.IsOver;
		};

		manager.GetStreamForAssembly(assembly);
		Exception? exception = thread!.Finish();

		using (Assert.Multiple())
		{
			await Assert.That(isOverTooEarly).IsFalse();
			await Assert.That(exception).IsNull();
		}
	}

	/// <summary>
	/// A type is in the cache before its fields are known, because it can have fields of its own type. Without the lock, the second thread
	/// gets it like that.
	/// </summary>
	[Test]
	public async Task TwoThreadsGetTheSameFinishedType()
	{
		ScriptManager manager = new(_ => { });
		AssemblyDefinition assembly = CreateAssembly(AssemblyName);
		InterruptedType shop = new();
		assembly.ManifestModule!.TopLevelTypes.Add(shop);
		manager.Add(assembly);
		ScriptIdentifier script = new(AssemblyName, "", "Shop");
		SerializableType? second = null;
		SecondThread? thread = null;
		bool isOverTooEarly = false;
		shop.Interruption = () =>
		{
			thread = SecondThread.Interrupt(() => manager.TryGetSerializableType(script, UnityVersion.V_2022, out second, out _));
			isOverTooEarly = thread.IsOver;
		};

		manager.TryGetSerializableType(script, UnityVersion.V_2022, out SerializableType? first, out string? failureReason);
		Exception? exception = thread!.Finish();

		using (Assert.Multiple())
		{
			await Assert.That(failureReason).IsNull();
			await Assert.That(isOverTooEarly).IsFalse();
			await Assert.That(exception).IsNull();
			await Assert.That(first).IsNotNull();
			await Assert.That(second).IsSameReferenceAs(first);
		}
	}

	[Test]
	public async Task AnAssemblyCanBeAddedWhileSomebodyGoesThroughThem()
	{
		ScriptManager manager = new(_ => { });
		manager.Add(CreateAssembly("First"));
		manager.Add(CreateAssembly("Second"));

		List<string> names = [];
		foreach (AssemblyDefinition assembly in manager.GetAssemblies())
		{
			names.Add(assembly.Name!);
			manager.Add(CreateAssembly($"Behind{assembly.Name}"));
		}

		using (Assert.Multiple())
		{
			await Assert.That(string.Join(' ', names)).IsEqualTo("First Second");
			await Assert.That(manager.GetAssemblies().Count()).IsEqualTo(4);
		}
	}

	private static AssemblyDefinition CreateAssembly(string name)
	{
		AssemblyDefinition assembly = new(name, new Version(1, 0, 0, 0));
		assembly.Modules.Add(new ModuleDefinition($"{name}.dll"));
		return assembly;
	}

	private static byte[] CreateAssemblyFile()
	{
		AssemblyDefinition assembly = CreateAssembly(AssemblyName);
		ModuleDefinition module = assembly.ManifestModule!;
		module.TopLevelTypes.Add(new TypeDefinition(null, "Shop", TypeAttributes.Public, module.CorLibTypeFactory.Object.Type));
		using MemoryStream stream = new();
		module.Write(stream);
		return stream.ToArray();
	}

	private sealed class ScriptManager(Action<string> requestAssembly) : BaseManager(requestAssembly)
	{
		public override ScriptingBackend ScriptingBackend => ScriptingBackend.Mono;
	}

	/// <summary>
	/// Runs <see cref="Interruption"/> when somebody asks for its fields for the first time.
	/// </summary>
	private sealed class InterruptedType() : TypeDefinition(null, "Shop", TypeAttributes.Public)
	{
		public Action? Interruption { get; set; }

		protected override IList<FieldDefinition> GetFields()
		{
			Action? interruption = Interruption;
			Interruption = null;
			interruption?.Invoke();
			return base.GetFields();
		}
	}

	/// <summary>
	/// Runs <see cref="Interruption"/> when somebody asks for its modules for the first time, so in the middle of writing it.
	/// </summary>
	private sealed class InterruptedAssembly() : AssemblyDefinition(AssemblyName, new Version(1, 0, 0, 0))
	{
		public Action? Interruption { get; set; }

		protected override IList<ModuleDefinition> GetModules()
		{
			IList<ModuleDefinition> modules = base.GetModules();
			modules.Add(new ModuleDefinition($"{AssemblyName}.dll"));
			Action? interruption = Interruption;
			Interruption = null;
			interruption?.Invoke();
			return modules;
		}
	}
}
