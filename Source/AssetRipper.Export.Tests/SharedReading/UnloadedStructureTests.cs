using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Generics;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Import.Structure.Assembly.Serializable;
using AssetRipper.IO.Files.SerializedFiles;
using AssetRipper.Primitives;
using AssetRipper.SerializationLogic;
using AssetRipper.SourceGenerated.Classes.ClassID_114;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using AssetRipper.SourceGenerated.Extensions;
using System.Reflection;

namespace AssetRipper.Export.Tests.SharedReading;

/// <summary>
/// The fields of a script are read when somebody needs them, which can be an export and a page at the same time.
/// </summary>
internal class UnloadedStructureTests
{
	private const int Price = 1234;

	[Test]
	public async Task TwoThreadsGetTheSameStructure()
	{
		ScriptManager manager = new();
		IMonoBehaviour behaviour = CreateBehaviour(manager, out UnloadedStructure unloaded);
		SerializableStructure? second = null;
		SecondThread? thread = null;
		manager.Interruption = () => thread = SecondThread.Interrupt(() => second = unloaded.LoadStructure());

		SerializableStructure? first = unloaded.LoadStructure();
		Exception? exception = thread!.Finish();

		using (Assert.Multiple())
		{
			await Assert.That(exception).IsNull();
			await Assert.That(first).IsNotNull();
			await Assert.That(second).IsSameReferenceAs(first);
			await Assert.That(behaviour.Structure).IsSameReferenceAs(first);
			await Assert.That(manager.Reads).IsEqualTo(1);
		}
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public async Task WhoComesTooLateGetsTheResult(bool isReadable)
	{
		ScriptManager manager = new();
		manager.IsReadable = isReadable;
		IMonoBehaviour behaviour = CreateBehaviour(manager, out UnloadedStructure unloaded);

		SerializableStructure? first = unloaded.LoadStructure();
		SerializableStructure? second = unloaded.LoadStructure();

		using (Assert.Multiple())
		{
			await Assert.That(first is not null).IsEqualTo(isReadable);
			await Assert.That(second).IsSameReferenceAs(first);
			await Assert.That(behaviour.Structure).IsSameReferenceAs(first);
		}
	}

	/// <summary>
	/// Another thread loads the fields after this one has seen that they are not loaded.
	/// </summary>
	[Test]
	public async Task FieldsThatAreLoadedMeanwhileAreNotMissing()
	{
		IMonoBehaviour behaviour = CreateBehaviour(new ScriptManager(), out UnloadedStructure unloaded);
		IMonoBehaviour changing = ChangingBehaviour.Create(behaviour, () => unloaded.LoadStructure());

		SerializableStructure? structure = changing.LoadStructure();

		using (Assert.Multiple())
		{
			await Assert.That(structure).IsNotNull();
			await Assert.That(structure).IsSameReferenceAs(behaviour.Structure);
		}
	}

	[Test]
	public async Task ACopyLeavesTheMonoBehaviourAsItIs()
	{
		ScriptManager manager = new();
		IMonoBehaviour behaviour = CreateBehaviour(manager, out UnloadedStructure unloaded);

		SerializableStructure? first = unloaded.ReadCopy(out string? failureReason);
		SerializableStructure? second = unloaded.ReadCopy(out _);

		using (Assert.Multiple())
		{
			await Assert.That(first!["price"].AsInt32).IsEqualTo(Price);
			await Assert.That(failureReason).IsNull();
			await Assert.That(second).IsNotSameReferenceAs(first);
			await Assert.That(behaviour.Structure).IsSameReferenceAs(unloaded);
		}
	}

	[Test]
	public async Task ACopyOfUnreadableFieldsHasAReason()
	{
		ScriptManager manager = new();
		manager.IsReadable = false;
		IMonoBehaviour behaviour = CreateBehaviour(manager, out UnloadedStructure unloaded);

		SerializableStructure? copy = unloaded.ReadCopy(out string? failureReason);

		using (Assert.Multiple())
		{
			await Assert.That(copy).IsNull();
			await Assert.That(failureReason).IsEqualTo(ScriptManager.FailureReason);
			await Assert.That(behaviour.Structure).IsSameReferenceAs(unloaded).Because("an export still has to write its warning");
		}
	}

	/// <remarks>
	/// The caches of the assembly manager and the metadata of the assemblies are filled while they are read.
	/// </remarks>
	[Test]
	public async Task ACopyWaitsForWhoIsReading()
	{
		ScriptManager manager = new();
		CreateBehaviour(manager, out UnloadedStructure unloaded);
		CreateBehaviour(manager, out UnloadedStructure other);
		SerializableStructure? copy = null;
		SecondThread? thread = null;
		bool isOverTooEarly = false;
		manager.Interruption = () =>
		{
			thread = SecondThread.Interrupt(() => copy = other.ReadCopy(out _));
			isOverTooEarly = thread.IsOver;
		};

		unloaded.LoadStructure();
		Exception? exception = thread!.Finish();

		using (Assert.Multiple())
		{
			await Assert.That(isOverTooEarly).IsFalse();
			await Assert.That(exception).IsNull();
			await Assert.That(copy!["price"].AsInt32).IsEqualTo(Price);
		}
	}

	private static IMonoBehaviour CreateBehaviour(IAssemblyManager manager, out UnloadedStructure unloaded)
	{
		ProcessedAssetCollection collection = AssetCreator.CreateCollection(UnityVersion.V_2022);
		IMonoScript script = collection.CreateMonoScript();
		script.ClassName_R = "Shop";
		script.AssemblyName = "Assembly-CSharp";
		IMonoBehaviour behaviour = collection.CreateMonoBehaviour();
		behaviour.ScriptP = script;
		unloaded = new UnloadedStructure(behaviour, manager, new ReadOnlyArraySegment<byte>(BitConverter.GetBytes(Price)), false);
		behaviour.Structure = unloaded;
		return behaviour;
	}

	/// <summary>
	/// Knows one script with one field.
	/// </summary>
	private sealed class ScriptManager : BaseManager, IAssemblyManager
	{
		public const string FailureReason = "It has no fields.";

		public ScriptManager() : base(_ => { })
		{
		}

		/// <summary>
		/// Runs once, when the type is looked up.
		/// </summary>
		public Action? Interruption { get; set; }

		public bool IsReadable { get; set; } = true;

		public int Reads { get; private set; }

		bool IAssemblyManager.IsSet => true;

		ScriptIdentifier IAssemblyManager.GetScriptID(string assembly, string @namespace, string name)
		{
			return new ScriptIdentifier(assembly, @namespace, name);
		}

		bool IAssemblyManager.IsValid(ScriptIdentifier scriptID)
		{
			return true;
		}

		bool ITypeResolver.TryGetSerializableType(ScriptIdentifier scriptID, UnityVersion version, [NotNullWhen(true)] out SerializableType? scriptType, [NotNullWhen(false)] out string? failureReason)
		{
			Reads++;
			Action? interruption = Interruption;
			Interruption = null;
			interruption?.Invoke();
			scriptType = IsReadable ? new ShopType() : null;
			failureReason = IsReadable ? null : FailureReason;
			return IsReadable;
		}
	}

	private sealed class ShopType : SerializableType
	{
		public ShopType() : base(null, PrimitiveType.Complex, "Shop")
		{
			Fields = [new(new IntType(), 0, "price", false)];
			MaxDepth = 1;
		}
	}

	private sealed class IntType : SerializableType
	{
		public IntType() : base(null, PrimitiveType.Int, "int")
		{
			MaxDepth = 0;
		}
	}

	/// <summary>
	/// A MonoBehaviour whose fields change right after somebody looked at them for the first time.
	/// </summary>
	public class ChangingBehaviour : DispatchProxy
	{
		private IMonoBehaviour? behaviour;
		private Action? change;

		public static IMonoBehaviour Create(IMonoBehaviour behaviour, Action change)
		{
			IMonoBehaviour result = Create<IMonoBehaviour, ChangingBehaviour>();
			ChangingBehaviour proxy = (ChangingBehaviour)result;
			proxy.behaviour = behaviour;
			proxy.change = change;
			return result;
		}

		protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
		{
			object? result = targetMethod!.Invoke(behaviour, args);
			if (targetMethod.Name == $"get_{nameof(IMonoBehaviour.Structure)}")
			{
				change?.Invoke();
				change = null;
			}
			return result;
		}
	}
}
