using AsmResolver.DotNet;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects;
using AssetRipper.Export.UnityProjects.ProjectRepair.Sources;
using AssetRipper.Export.UnityProjects.ScriptRecovery;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.Import.Configuration;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;
using System.Reflection.Metadata.Ecma335;
using Attribute = ICSharpCode.Decompiler.CSharp.Syntax.Attribute;

namespace AssetRipper.Export.Tests.ProjectRepair;

/// <summary>
/// Tests <see cref="ScriptDecompiler.OpenFile"/> and <see cref="OpenedScript"/> on the export of a small game.
/// </summary>
// Some of the exports use the script recovery features, which would search this machine for packages.
[NotInParallel(nameof(ScriptRecoveryContext.ScanLocalPackages))]
internal class OpenedScriptTests
{
	private const string Folder = "Assets/Scripts/Assembly-CSharp";
	private const string DoorFile = "Game/Door.cs";

	private const string Source = """
		using System;
		using System.Collections.Generic;
		using UnityEngine;

		public static class Texts
		{
			public const string Odd = "tab\t quote\" line\n next \u2028 \0 \ud83d\ude00";
			public static readonly float[] Numbers = { 0.1f, float.NaN, -0f, 1e30f };
			public static string Join(IEnumerable<string> parts) { string all = $"{Odd}: "; foreach (string part in parts) { all += part; } return all; }
		}

		namespace Game
		{
			public interface IOpen
			{
				void Open();
			}

			[Obsolete("Use a gate.")]
			public class Door : MonoBehaviour, IOpen
			{
				[SerializeField]
				private int speed = 3;

				public event Action Opened;

				public string Label { get; set; }

				public int Speed
				{
					get { return speed * 2; }
					set { speed = value; }
				}

				public void Open()
				{
					speed++;
					Action opened = Opened;
					if (opened != null)
					{
						opened();
					}
				}

				public IEnumerator<int> Count(int last)
				{
					for (int i = 0; i < last; i++)
					{
						yield return i * speed;
					}
				}

				public Func<int, int> Add(int more) { return x => x + more + speed; }

				private enum Side { Left, Right = 5 }
			}

			public struct Box { public int Size; }

			public struct Box<T> where T : class { public T Value; public Box<T> Next(T value) { Box<T> next; next.Value = value ?? Value; return next; } }
		}
		""";

	private bool scanLocalPackages;

	[Before(HookType.Test)]
	public void SetUp()
	{
		scanLocalPackages = ScriptRecoveryContext.ScanLocalPackages;
		ScriptRecoveryContext.ScanLocalPackages = false;
	}

	[After(HookType.Test)]
	public void TearDown()
	{
		ScriptRecoveryContext.ScanLocalPackages = scanLocalPackages;
	}

	[Test]
	[Arguments(ScriptContentLevel.Level2, false, false)]
	[Arguments(ScriptContentLevel.Level3, false, false)]
	[Arguments(ScriptContentLevel.Level2, true, false)]
	[Arguments(ScriptContentLevel.Level2, false, true)]
	public async Task EveryFileOfTheExportOpensAgainWithTheSameText(ScriptContentLevel level, bool justMakeItCompile, bool fullNames)
	{
		SmallGame game = await SmallGame.Export(Source, settings =>
		{
			settings.ImportSettings.ScriptContentLevel = level;
			settings.ExportSettings.JustMakeItCompile = justMakeItCompile;
			settings.ExportSettings.ScriptTypesFullyQualified = fullNames;
		});
		string[] scripts = [.. game.Scripts];

		using (Assert.Multiple())
		{
			await Assert.That(scripts).Contains($"{Folder}/{DoorFile}");
			await Assert.That(scripts).Contains($"{Folder}/Texts.cs");
			await Assert.That(game.ReadText($"{Folder}/{DoorFile}").Contains("speed * 2", StringComparison.Ordinal)).IsNotEqualTo(justMakeItCompile);
			foreach (string script in scripts.Where(script => !script.EndsWith("/Properties/AssemblyInfo.cs", StringComparison.Ordinal)))
			{
				OpenedScript? opened = Open(game, script[(Folder.Length + 1)..]);
				await Assert.That(opened?.Text).IsEqualTo(game.ReadText(script)).Because(script);
			}
		}
	}

	[Test]
	public async Task AFileHasAllTypesThatTheExportWroteToIt()
	{
		SmallGame game = await SmallGame.Export(Source);

		OpenedScript script = Open(game, "Game/Box.cs")!;

		await Assert.That(script.Tree.Descendants.OfType<TypeDeclaration>().Select(type => type.TypeParameters.Count)).IsEquivalentTo([0, 1]);
	}

	[Test]
	public async Task FilesWithoutTypesAreNotOpened()
	{
		SmallGame game = await SmallGame.Export(Source);

		using (Assert.Multiple())
		{
			await Assert.That(Open(game, "Properties/AssemblyInfo.cs")).IsNull();
			await Assert.That(Open(game, "Game/Window.cs")).IsNull();
			await Assert.That(Open(game, "game/DOOR.cs")).IsNotNull().Because("Windows and the decompiler do not tell upper and lower case apart");
		}
	}

	[Test]
	public async Task APositionFindsTheInnermostNode()
	{
		SmallGame game = await SmallGame.Export(Source);
		OpenedScript script = Open(game, DoorFile)!;

		AstNode? method = FindText(script, "public void Open()", "Open");
		AstNode? getter = FindText(script, "return speed * 2;", "return");
		AstNode? keyword = FindText(script, "get;", "get");
		AstNode? field = FindText(script, "private int speed", "speed");
		AstNode? fieldType = FindText(script, "private int speed", "int");
		AstNode? attribute = FindText(script, "[SerializeField]", "SerializeField");
		AstNode? baseType = FindText(script, "class Door : MonoBehaviour", "MonoBehaviour");
		AstNode? statement = FindText(script, "speed++;", "speed++");

		using (Assert.Multiple())
		{
			await Assert.That(Around<MethodDeclaration>(method)?.Name).IsEqualTo("Open");
			await Assert.That((Around<Accessor>(getter)?.Parent as PropertyDeclaration)?.Name).IsEqualTo("Speed");
			await Assert.That((Around<Accessor>(keyword)?.Parent as PropertyDeclaration)?.Name).IsEqualTo("Label");
			await Assert.That(Around<VariableInitializer>(field)?.Name).IsEqualTo("speed");
			await Assert.That(Around<FieldDeclaration>(field)).IsNotNull();
			await Assert.That(fieldType).IsTypeOf<PrimitiveType>();
			await Assert.That(Around<Attribute>(attribute)?.Type.ToString()).IsEqualTo("SerializeField");
			await Assert.That(baseType?.AncestorsAndSelf.OfType<AstType>().LastOrDefault()?.Parent is TypeDeclaration { Name: "Door" }).IsTrue();
			await Assert.That(Around<Statement>(statement)?.ToString()?.Trim()).IsEqualTo("speed++;");
			await Assert.That(Around<MethodDeclaration>(statement)?.Name).IsEqualTo("Open");
		}
	}

	[Test]
	public async Task APositionOutsideOfTheCodeFindsNothing()
	{
		SmallGame game = await SmallGame.Export(Source);
		OpenedScript script = Open(game, DoorFile)!;

		await Assert.That(script.Find(script.Text.Split('\n').Length + 5, 1)).IsNull();
	}

	[Test]
	public async Task PositionsAreRightAgainAfterAChange()
	{
		SmallGame game = await SmallGame.Export(Source);
		OpenedScript script = Open(game, DoorFile)!;
		string before = script.Text;
		await Assert.That(script.Print()).IsEqualTo(before).Because("nothing changed");

		// A copy from before a change is how a repair is taken back.
		SyntaxTree copy = (SyntaxTree)script.Tree.Clone();
		script.Tree.Descendants.OfType<PropertyDeclaration>().Single(property => property.Name == "Label").Remove();
		string after = script.Print();
		MethodDeclaration? moved = Around<MethodDeclaration>(FindText(script, "public void Open()", "Open"));
		script.Tree = copy;
		string restored = script.Print();
		MethodDeclaration? back = Around<MethodDeclaration>(FindText(script, "public void Open()", "Open"));

		using (Assert.Multiple())
		{
			await Assert.That(after).DoesNotContain("Label");
			await Assert.That(moved?.Name).IsEqualTo("Open");
			await Assert.That(restored).IsEqualTo(before);
			await Assert.That(back?.Name).IsEqualTo("Open");
			await Assert.That((back?.GetSymbol() as IMethod)?.FullName).IsEqualTo("Game.Door.Open").Because("a copy still knows what everything means");
		}
	}

	[Test]
	public async Task TheTokensOfTheTreeAreTheOnesOfTheWrittenLibrary()
	{
		SmallGame game = await SmallGame.Export(Source);
		OpenedScript script = Open(game, DoorFile)!;
		AssemblyDefinition assembly = GetAssembly(game);
		MemoryStream stream = (MemoryStream)game.Data.AssemblyManager.GetStreamForAssembly(assembly);
		ModuleDefinition written = ModuleDefinition.FromBytes(stream.ToArray());

		EntityDeclaration[] members = [.. script.Tree.Descendants.OfType<EntityDeclaration>().Where(member => member is MethodDeclaration or Accessor)];

		using (Assert.Multiple())
		{
			await Assert.That(members.Length).IsGreaterThan(5);
			foreach (EntityDeclaration member in members)
			{
				IMethod method = (IMethod)member.GetSymbol()!;
				MethodDefinition found = (MethodDefinition)written.LookupMember(MetadataTokens.GetToken(method.MetadataToken));
				await Assert.That(found.Name?.ToString()).IsEqualTo(method.Name);
				await Assert.That(found.DeclaringType?.FullName).IsEqualTo(method.DeclaringType.FullName);
			}
		}
	}

	private static AssemblyDefinition GetAssembly(SmallGame game)
	{
		return game.Data.AssemblyManager.GetAssemblies().Single(assembly => assembly.Name == "Assembly-CSharp");
	}

	private static OpenedScript? Open(SmallGame game, string file)
	{
		ScriptExporter exporter = ExportHandler.CreateScriptExporter(game.Data, game.Settings);
		return exporter.Decompiler.OpenFile(GetAssembly(game), file, $"{Folder}/{file}");
	}

	private static T? Around<T>(AstNode? node) where T : AstNode
	{
		return node?.AncestorsAndSelf.OfType<T>().FirstOrDefault();
	}

	/// <summary>
	/// Finds the node at the first character of a word.
	/// </summary>
	/// <param name="script">The script.</param>
	/// <param name="line">A part of the line that no other line has.</param>
	/// <param name="word">The word inside of that part.</param>
	private static AstNode? FindText(OpenedScript script, string line, string word)
	{
		string[] lines = script.Text.Split('\n');
		int index = lines.Index().Single(pair => pair.Item.Contains(line, StringComparison.Ordinal)).Index;
		int column = lines[index].IndexOf(line, StringComparison.Ordinal) + line.IndexOf(word, StringComparison.Ordinal);
		return script.Find(index + 1, column + 1);
	}
}
