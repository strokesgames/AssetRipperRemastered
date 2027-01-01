using AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;
using System.Reflection;
using Assembly = System.Reflection.Assembly;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// The code of a game cannot reach anything outside of a test.
/// </summary>
internal class SandboxTests
{
	private const string Source = """
		using System;
		using System.IO;
		using System.Net.Sockets;
		using System.Diagnostics;
		using System.Runtime.InteropServices;
		public static class Game
		{
			public static void Delete(string path) { File.Delete(path); }
			public static void DeleteLater(string path, bool isLate) { Action<string> action = File.Delete; if (isLate) { action(path); } }
			public static string Read(string path) { using (StreamReader reader = new StreamReader(path)) { return reader.ReadToEnd(); } }
			public static void Connect() { new TcpClient().Connect("localhost", 1); }
			public static void Start() { Process.Start("notepad"); }
			public static void Leave() { Environment.Exit(5); }
			public static int Sometimes(string path, bool isWrong) { if (isWrong) { File.Delete(path); } return path.Length; }
			public static string Join(string a, string b) { return Path.Combine(a, b); }
			[DllImport("kernel32.dll")] public static extern uint GetCurrentProcessId();
		}
		""";

	[Test]
	public async Task NothingComesOut()
	{
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(SandboxTests)}_{Guid.NewGuid():N}");
		Directory.CreateDirectory(folder);
		try
		{
			string file = Path.Combine(folder, "file.txt");
			await File.WriteAllTextAsync(file, "text");
			Type game = await Load(folder);

			using (Assert.Multiple())
			{
				await Assert.That(() => Call(game, "Delete", file)).Throws<NotSupportedException>();
				await Assert.That(() => Call(game, "DeleteLater", file, true)).Throws<NotSupportedException>();
				await Assert.That(() => Call(game, "Read", file)).Throws<NotSupportedException>();
				await Assert.That(() => Call(game, "Connect")).Throws<NotSupportedException>();
				await Assert.That(() => Call(game, "Start")).Throws<NotSupportedException>();
				await Assert.That(() => Call(game, "Leave")).Throws<NotSupportedException>();
				await Assert.That(() => Call(game, "Sometimes", file, true)).Throws<NotSupportedException>();
				await Assert.That(File.Exists(file)).IsTrue();
			}
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	[Test]
	public async Task EverythingElseStillRuns()
	{
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(SandboxTests)}_{Guid.NewGuid():N}");
		Directory.CreateDirectory(folder);
		try
		{
			Type game = await Load(folder);

			using (Assert.Multiple())
			{
				await Assert.That(Call(game, "Sometimes", "abc", false)).IsEqualTo(3);
				await Assert.That(Call(game, "Join", "a", "b")).IsEqualTo(Path.Combine("a", "b"));
				// The test answers for native libraries, and here it says nothing.
				await Assert.That(Call(game, "GetCurrentProcessId")).IsEqualTo(7u);
			}
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	}

	private static object? Call(Type type, string method, params object[] arguments)
	{
		return type.GetMethod(method)!.Invoke(null, BindingFlags.DoNotWrapExceptions, null, arguments, null);
	}

	private static async Task<Type> Load(string folder)
	{
		string runtime = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
		string[] references = [.. new[] { "System.Runtime", "System.Private.CoreLib", "System.Net.Sockets", "System.Net.Primitives", "System.Diagnostics.Process", "System.ComponentModel.Primitives", "System.Runtime.InteropServices" }.Select(n => Path.Combine(runtime, $"{n}.dll"))];
		await Assert.That(await SourceCompiler.Compile(Source, references, folder, "Game")).IsEmpty();
		byte[] code = new EngineRewriter(true).Read(Path.Combine(folder, "Game.dll"));
		Assembly assembly = Assembly.Load(code);
		assembly.GetType(EngineRewriter.HandlerType)!.GetField(EngineRewriter.HandlerField)!.SetValue(null, new Func<string, object?[], Type?, object?>((_, _, _) => 7u));
		return assembly.GetType("Game")!;
	}
}
