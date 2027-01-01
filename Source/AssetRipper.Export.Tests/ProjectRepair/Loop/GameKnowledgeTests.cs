using AssetRipper.Export.UnityProjects.ProjectRepair.Loop;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.Tests.ProjectRepair.Loop;

/// <summary>
/// Tests what the repair knows about the assemblies of the game: <see cref="GeneratedMethods"/>, <see cref="MemberUsage"/>,
/// <see cref="PlainConstructors"/> and <see cref="GameTypes"/>.
/// </summary>
internal class GameKnowledgeTests
{
	[Test]
	public async Task GeneratedMethodsBelongToTheMethodThatNeedsThem()
	{
		using CompiledGame game = await CompiledGame.Create(("Lib", """
			using System; using System.Collections.Generic;
			public class A<T>
			{
				public Func<int, int> One(int more) { return x => x + more; }
				public Func<int, int> Two() { return x => x * 2; }
				public Func<int, int> Three() { return x => x * 3; }
				public IEnumerable<int> Four() { yield return 4; }
				public int Five() { return Local(5); int Local(int x) { return x > 9 ? x : Local(x + 1); } }
				public int Six() { return Five(); }
			}
			"""));

		using (Assert.Multiple())
		{
			await Assert.That(Generated("One")).IsEquivalentTo(["One", ".ctor", "<One>b__0"]);
			await Assert.That(Generated("Two")).IsEquivalentTo(["Two", "<Two>b__1_0"]);
			await Assert.That(Generated("Four")).Contains("MoveNext").And.Contains("System.Collections.IEnumerator.Reset").And.DoesNotContain("<Two>b__1_0");
			await Assert.That(Generated("Five")).IsEquivalentTo(["Five", "<Five>g__Local|4_0"]);
			await Assert.That(Generated("Six")).IsEquivalentTo(["Six"]);
		}

		IEnumerable<string> Generated(string method)
		{
			IMember member = game.Find("Lib", "A`1", method);
			return game.GetNames("Lib", GeneratedMethods.AddTo(game.Libraries.Find("Lib")!, MemberTokens.GetMethods(member, "Lib")));
		}
	}

	[Test]
	public async Task AMemberIsUsedWhenOtherCodeNeedsIt()
	{
		using CompiledGame game = await CompiledGame.Create(
			("Lib", """
				using System;
				public interface IThing { void ByInterface(); }
				public class Base { public virtual void Overridden() { } }
				public class A : Base, IThing
				{
					public int Field; public int Never; public const int Constant = 3;
					public int Property { get; set; }
					public int NeverProperty { get; set; }
					public event Action Event;
					public void Direct() { }
					public void ByText() { }
					public void OnlyItself() { OnlyItself(); Action a = () => OnlyItself(); a(); }
					public void FromOutside() { }
					public void ByInterface() { }
					public override void Overridden() { }
					public void User() { Direct(); Field++; Property = 2; string s = "ByText"; Console.WriteLine(s); }
				}
				public class G<T> { public void Generic() { } public void NeverGeneric() { } }
				public class UseG { public void User() { new G<int>().Generic(); } }
				[AttributeUsage(AttributeTargets.All)] public class MarkAttribute : Attribute { public int Value; }
				"""),
			("Other", "public class B { public void User() { new A().FromOutside(); } }"));
		MemberUsage usage = new(game.Libraries);

		using (Assert.Multiple())
		{
			foreach (string used in (string[])["Field", "Constant", "Property", "Direct", "ByText", "FromOutside", "ByInterface", "Overridden"])
			{
				await Assert.That(usage.IsUsed(game.Find("Lib", "A", used))).IsTrue().Because(used);
			}
			foreach (string unused in (string[])["Never", "NeverProperty", "OnlyItself", "User"])
			{
				await Assert.That(usage.IsUsed(game.Find("Lib", "A", unused))).IsFalse().Because(unused);
			}
			await Assert.That(usage.IsUsed(game.Find("Lib", "G`1", "Generic"))).IsTrue();
			await Assert.That(usage.IsUsed(game.Find("Lib", "G`1", "NeverGeneric"))).IsFalse();
			await Assert.That(usage.IsUsed(game.Find("Lib", "MarkAttribute", "Value"))).IsTrue();
		}
	}

	[Test]
	public async Task APlainConstructorOnlyStoresValues()
	{
		const string Source = """
			using System; using System.Collections.Generic;
			public class Stores { public int A; public List<int> B = new(); public string C = "c"; public Stores() { } public Stores(int a) : this() { A = a; } }
			public class Inherits : Stores { public long D = 5; public Inherits() : base(3) { } }
			public class Prints { public Prints() { Console.WriteLine(); } }
			public class Loops { public Loops(int a) { while (a > 0) { a--; } } }
			public class Reads { public static int Count; public int A = Count; }
			public class Calls : Prints { }
			public class Unknown { public Unknown(int a) { throw new Exception(); } }
			""";
		using CompiledGame game = await CompiledGame.Create(("Lib", Source));
		IMethod stub = Constructor("Unknown", 1);
		int token = MemberTokens.GetToken(stub, "Lib");
		PlainConstructors constructors = new(game.Libraries, new StubTokens(new EmptyManager(), game.Libraries, _ => true));

		using (Assert.Multiple())
		{
			await Assert.That(token).IsNotEqualTo(0);
			await Assert.That(constructors.IsPlain(Constructor("Stores", 0))).IsTrue();
			await Assert.That(constructors.IsPlain(Constructor("Stores", 1))).IsTrue();
			await Assert.That(constructors.IsPlain(Constructor("Inherits", 0))).IsTrue();
			foreach ((string type, int count) in ((string, int)[])[("Prints", 0), ("Loops", 1), ("Reads", 0), ("Calls", 0), ("Unknown", 1)])
			{
				await Assert.That(constructors.IsPlain(Constructor(type, count))).IsFalse().Because(type);
			}
		}

		IMethod Constructor(string type, int parameters) => (IMethod)game.Find("Lib", type, ".ctor", parameters);
	}

	[Test]
	public async Task AnAssemblyIsFoundByNamespaceAndByPublicType()
	{
		using CompiledGame game = await CompiledGame.Create(("First", "namespace One.Two { public class A { } internal class Hidden { } }"), ("Second", "namespace One.Two { public class B<T> { } }"));
		GameTypes types = new(game.Libraries);

		using (Assert.Multiple())
		{
			await Assert.That(types.FindAssembly("One.Two", ["Second", "First"])).IsEqualTo("Second");
			await Assert.That(types.FindAssembly("One.Two.A", ["Second", "First"])).IsEqualTo("First");
			await Assert.That(types.FindAssembly("One.Two.B", ["First", "Second"])).IsEqualTo("Second");
			await Assert.That(types.FindAssembly("One.Two.Hidden", ["First", "Second"])).IsNull();
			await Assert.That(types.FindAssembly("One.Two.A", ["Second", "Missing"])).IsNull();
		}
	}

	private sealed class EmptyManager() : AssetRipper.Import.Structure.Assembly.Managers.BaseManager(_ => { });
}
