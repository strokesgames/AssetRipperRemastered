using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Export.UnityProjects.ProjectRepair.Unity;
using System.Diagnostics;

namespace AssetRipper.Export.Tests.ProjectRepair.Unity;

internal class ChildProcessesTests
{
	private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

	private static string ChildName => OperatingSystem.IsWindows() ? "ping" : "sleep";

	[Test]
	public async Task AChildIsEndedAfterItsParentIsOver()
	{
		using RepairFolder folder = new();
		string started = Path.Combine(folder.EditorPath, "started");
		using ToolProcess other = StartProgram(folder, "other", new TestProgram().Hang());
		using ToolProcess program = StartProgram(folder, "program", new TestProgram().Pause().StartChild().CreateFile(started).Pause());
		using ChildProcesses children = new(program.Id);
		// Outside of Windows, the pause has the name of the child.
		await WaitFor(() => File.Exists(started) && HasChild(children));
		await Assert.That(program.WaitForExit(Limit)).IsTrue();

		children.Update();
		IReadOnlyList<string> left = children.Names;
		children.Dispose();

		using (Assert.Multiple())
		{
			await Assert.That(left.Contains(ChildName, StringComparer.OrdinalIgnoreCase)).IsTrue();
			await Assert.That(children.Names).IsEmpty();
			await Assert.That(other.WaitForExit(TimeSpan.Zero)).IsFalse().Because("it has the same name, but somebody else started it.");
		}
	}

	[Test]
	public async Task OnlyTheChildWithTheNameIsEnded()
	{
		using RepairFolder folder = new();
		string started = Path.Combine(folder.EditorPath, "started");
		using ToolProcess program = StartProgram(folder, "program", new TestProgram().Pause().StartChild().CreateFile(started).Work());
		using ChildProcesses children = new(program.Id);
		await WaitFor(() => File.Exists(started) && HasChild(children));

		int wrongName = children.End("adb");
		int rightName = children.End(ChildName);

		using (Assert.Multiple())
		{
			await Assert.That(wrongName).IsEqualTo(0);
			await Assert.That(rightName).IsEqualTo(1);
			await Assert.That(program.WaitForExit(TimeSpan.Zero)).IsFalse();
		}
		children.Dispose();
		await Assert.That(program.WaitForExit(Limit)).IsTrue();
	}

	[Test]
	public async Task AProgramOfSomebodyElseIsOnlyAddedIfNameAndAgeFit()
	{
		using RepairFolder folder = new();
		using ToolProcess older = StartProgram(folder, "older", new TestProgram().Hang());
		// The start times of Linux are not exact.
		await Task.Delay(100);
		using ToolProcess program = StartProgram(folder, "program", new TestProgram().Hang());
		await Task.Delay(100);
		using ToolProcess younger = StartProgram(folder, "younger", new TestProgram().Hang());
		using ChildProcesses children = new(program.Id);

		using (Assert.Multiple())
		{
			await Assert.That(children.Add(older.Id, GetName(older.Id))).IsFalse();
			await Assert.That(children.Add(younger.Id, "Unity.ILPP.Runner")).IsFalse();
			await Assert.That(children.Add(younger.Id, GetName(younger.Id))).IsTrue();
		}
		children.Dispose();
		using (Assert.Multiple())
		{
			await Assert.That(younger.WaitForExit(Limit)).IsTrue();
			await Assert.That(older.WaitForExit(TimeSpan.Zero)).IsFalse();
		}
	}

	[Test]
	public async Task ASharedProgramGoesOn()
	{
		using RepairFolder folder = new();
		string started = Path.Combine(folder.EditorPath, "started");
		using ToolProcess program = StartProgram(folder, "program", new TestProgram().Pause().StartChild(30).CreateFile(started).Work());
		ChildProcesses children = new(program.Id, ChildName);
		// Windows shows a child before it runs. If its parent ends in this moment, it never does.
		await WaitFor(() => HasChild(children) && File.Exists(started));

		children.Dispose();

		using (Assert.Multiple())
		{
			await Assert.That(program.WaitForExit(Limit)).IsTrue();
			await Assert.That(children.Names.Contains(ChildName, StringComparer.OrdinalIgnoreCase)).IsTrue();
		}
	}

	/// <summary>
	/// A busy computer can give the program time to start others before anybody watches it.
	/// </summary>
	[Test]
	public async Task AChildThatWasThereFirstIsEndedToo()
	{
		using RepairFolder folder = new();
		string started = Path.Combine(folder.EditorPath, "started");
		using ToolProcess program = StartProgram(folder, "program", new TestProgram().StartChild().CreateFile(started).Work());
		await WaitFor(() => File.Exists(started));

		using ChildProcesses children = new(program.Id);

		await Assert.That(HasChild(children)).IsTrue();
		children.Dispose();
		await Assert.That(children.Names).IsEmpty();
	}

	/// <summary>
	/// The program that starts the child is over long before anybody looks.
	/// </summary>
	[Test]
	public async Task WindowsKnowsAChildWhoseParentWasNeverSeen()
	{
		Skip.Unless(OperatingSystem.IsWindows(), "Other systems do not know this.");
		using RepairFolder folder = new();
		string inner = new TestProgram().StartChild().Save(folder.EditorPath, "inner");
		using ToolProcess program = StartProgram(folder, "program", new TestProgram().Pause().Add($"cmd /c \"{inner}\"", ""));
		using ChildProcesses children = new(program.Id);
		await Assert.That(program.WaitForExit(Limit)).IsTrue();

		await Assert.That(HasChild(children)).IsTrue();
		children.Dispose();
		await Assert.That(children.Names).IsEmpty();
	}

	[Test]
	public async Task WorkIsNoticed()
	{
		using RepairFolder folder = new();
		using ToolProcess waiting = StartProgram(folder, "waiting", new TestProgram().Hang());
		using ToolProcess working = StartProgram(folder, "working", new TestProgram().Work());
		using ChildProcesses waitingChildren = new(waiting.Id);
		using ChildProcesses workingChildren = new(working.Id);
		TimeSpan used = TimeSpan.Zero;

		await WaitFor(() => (used += workingChildren.Update()) > TimeSpan.FromMilliseconds(200));
		// The first call counts the start of the program.
		waitingChildren.Update();
		await Task.Delay(500);

		using (Assert.Multiple())
		{
			await Assert.That(used).IsGreaterThan(TimeSpan.FromMilliseconds(200));
			await Assert.That(waitingChildren.Update()).IsLessThan(TimeSpan.FromMilliseconds(200));
		}
	}

	[Test]
	public async Task TheTableHasThisProgramWithItsParent()
	{
		using RepairFolder folder = new();
		using ToolProcess program = StartProgram(folder, "program", new TestProgram().Hang());

		await Assert.That(ProcessTable.Read()).Contains((program.Id, Environment.ProcessId));
	}

	private static ToolProcess StartProgram(RepairFolder folder, string name, TestProgram program)
	{
		return ToolProcess.Start(program.Save(folder.EditorPath, name), [], Path.GetTempPath());
	}

	private static string GetName(int id)
	{
		using Process process = Process.GetProcessById(id);
		return process.ProcessName;
	}

	private static bool HasChild(ChildProcesses children)
	{
		children.Update();
		return children.Names.Contains(ChildName, StringComparer.OrdinalIgnoreCase);
	}

	private static async Task WaitFor(Func<bool> condition)
	{
		Stopwatch time = Stopwatch.StartNew();
		while (!condition.Invoke() && time.Elapsed < Limit)
		{
			await Task.Delay(50);
		}
		await Assert.That(time.Elapsed).IsLessThan(Limit);
	}
}
