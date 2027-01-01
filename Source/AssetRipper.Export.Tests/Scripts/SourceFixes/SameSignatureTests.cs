using AsmResolver.DotNet;
using AssetRipper.Processing.Assemblies;

namespace AssetRipper.Export.Tests.Scripts.SourceFixes;

/// <summary>
/// Tests that methods which C# cannot tell apart get different names (CS0111, CS0663).
/// </summary>
internal class SameSignatureTests
{
	private const string Library = "Game.Library";
	private const string Scripts = "Assembly-CSharp";

	private static readonly (string, string)[] Sources =
	[
		(Library, """
			namespace Game
			{
				public class Reader
				{
					public int ReadNumber(string text) { return text.Length; }
					public string ReadText(string text) { return text; }
					public void Fill(ref int value) { value++; }
					public void Clear(out int value) { value = 0; }
					public virtual int Open() { return 1; }
					public virtual bool Close() { return true; }
				}
			}
			"""),
		(Scripts, """
			namespace Game
			{
				public class LoudReader : Reader
				{
					public override int Open() { return 2; }
					public override bool Close() { return false; }

					public int Use(Reader other)
					{
						int count = 0;
						other.Clear(out count);
						other.Fill(ref count);
						return other.ReadNumber(other.ReadText("door")) + count + (other.Close() ? other.Open() : 0);
					}
				}
			}
			"""),
	];

	[Test]
	public async Task AllButOneMethodGetAnotherName()
	{
		FaultyGame game = await FaultyGame.Create(GiveEqualNames, Sources);

		ExportedGame before = await game.Export(typeof(SameSignatureProcessor));
		ExportedGame after = await game.Export();

		string script = after.GetScript("LoudReader");
		using (Assert.Multiple())
		{
			await Assert.That(before.ErrorCodes).Contains("CS0111").And.Contains("CS0663").Because(string.Join('\n', before.Errors));
			await Assert.That(after.Errors).IsEmpty();
			await Assert.That(after.GetScript("Reader")).Contains("public int RRRR(").And.Contains("public string RRRR_String(");
			await Assert.That(script).Contains("other.RRRR(other.RRRR_String(\"door\"))").Because("the calls follow the right method");
			await Assert.That(script).Contains("override int VVVV()").And.Contains("override bool VVVV_Boolean()").Because("a whole hierarchy gets the name");
		}
	}

	[Test]
	public async Task NameThatTheCodeLoadsAsTextStays()
	{
		(string, string)[] sources = [Sources[0], (Scripts, """namespace Game { public class Caller { public string Name { get { return "RRRR"; } } } }""")];
		FaultyGame game = await FaultyGame.Create(GiveEqualNames, sources);
		LoadedGame loaded = game.Load();

		new SameSignatureProcessor(_ => new HashSet<string>([Library, Scripts])).Process(loaded.Data);

		using (Assert.Multiple())
		{
			await Assert.That(loaded.GetType("Game.Reader").Methods.Count(m => m.Name == "RRRR")).IsEqualTo(2);
			await Assert.That(loaded.GetType("Game.Reader").Methods.Count(m => m.Name == "VVVV")).IsEqualTo(1);
		}
	}

	[Test]
	public async Task OverloadsThatTheLanguageKnowsAreNotChanged()
	{
		FaultyGame game = await FaultyGame.Create(_ => { }, (Scripts, """
			namespace Game
			{
				public struct Meters
				{
					public float Value;
					public static explicit operator int(Meters meters) { return (int)meters.Value; }
					public static explicit operator float(Meters meters) { return meters.Value; }
				}

				public class Shape
				{
					public int Scale(int value) { return value; }
					public int Scale(ref int value) { return value; }
					public int Scale<T>(int value) { return value; }
				}
			}
			"""));

		ExportedGame before = await game.Export(typeof(SameSignatureProcessor));
		ExportedGame after = await game.Export();

		using (Assert.Multiple())
		{
			await Assert.That(before.Errors).IsEmpty();
			await Assert.That(after.AllText).IsEqualTo(before.AllText);
		}
	}

	private static void GiveEqualNames(LoadedGame game)
	{
		game.RenameMethods("ReadNumber", "RRRR");
		game.RenameMethods("ReadText", "RRRR");
		game.RenameMethods("Fill", "FFFF");
		game.RenameMethods("Clear", "FFFF");
		game.RenameMethods("Open", "VVVV");
		game.RenameMethods("Close", "VVVV");
	}
}
