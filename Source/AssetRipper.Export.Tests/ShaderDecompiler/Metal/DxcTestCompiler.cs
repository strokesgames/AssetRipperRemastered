using System.Diagnostics;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Metal;

/// <summary>
/// Compiles HLSL with DXC from the Windows SDK, for output that needs Shader Model 6, such as wave and quad intrinsics.
/// </summary>
/// <remarks>
/// d3dcompiler_47 stops at Shader Model 5.1, and Unity compiles passes with <c>#pragma use_dxc</c> with DXC. The newest
/// <c>dxc.exe</c> of the installed Windows 10 or 11 SDKs is used; the tests that need it skip when there is none.
/// </remarks>
internal static class DxcTestCompiler
{
	public const string Requirement = "Needs dxc.exe from the Windows SDK.";

	private static readonly Lazy<string?> Executable = new(FindExecutable);

	/// <summary>
	/// The result of a compilation.
	/// </summary>
	/// <param name="Success">Whether DXC compiled the source.</param>
	/// <param name="Messages">DXC's errors and warnings.</param>
	public sealed record class Result(bool Success, string Messages);

	/// <summary>
	/// Compiles <paramref name="source"/> for <paramref name="profile"/>, such as <c>ps_6_0</c>, or skips the test when DXC
	/// is not installed.
	/// </summary>
	public static Result Compile(string source, string entryPoint, string profile)
	{
		Skip.Unless(Executable.Value is not null, Requirement);
		string directory = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"dxc_{Guid.NewGuid():N}");
		Directory.CreateDirectory(directory);
		try
		{
			string input = Path.Combine(directory, "shader.hlsl");
			File.WriteAllText(input, source);
			ProcessStartInfo info = new(Executable.Value!);
			info.ArgumentList.Add("-nologo");
			info.ArgumentList.Add("-T");
			info.ArgumentList.Add(profile);
			info.ArgumentList.Add("-E");
			info.ArgumentList.Add(entryPoint);
			info.ArgumentList.Add("-Fo");
			info.ArgumentList.Add(Path.Combine(directory, "shader.dxil"));
			info.ArgumentList.Add(input);
			info.RedirectStandardOutput = true;
			info.RedirectStandardError = true;
			info.UseShellExecute = false;
			info.CreateNoWindow = true;
			using Process process = Process.Start(info) ?? throw new InvalidOperationException("DXC did not start.");
			Task<string> output = process.StandardOutput.ReadToEndAsync();
			Task<string> errors = process.StandardError.ReadToEndAsync();
			if (!process.WaitForExit(TimeSpan.FromMinutes(1)))
			{
				process.Kill();
				return new Result(false, "DXC did not finish within a minute.");
			}
			return new Result(process.ExitCode == 0, errors.Result + output.Result);
		}
		finally
		{
			Directory.Delete(directory, true);
		}
	}

	private static string? FindExecutable()
	{
		if (!OperatingSystem.IsWindows())
		{
			return null;
		}
		string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Windows Kits", "10", "bin");
		if (!Directory.Exists(root))
		{
			return null;
		}
		return Directory.EnumerateDirectories(root)
			.Select(d => (Directory: d, Version: Version.TryParse(Path.GetFileName(d), out Version? version) ? version : null))
			.Where(d => d.Version is not null)
			.OrderByDescending(d => d.Version)
			.Select(d => Path.Combine(d.Directory, "x64", "dxc.exe"))
			.FirstOrDefault(File.Exists);
	}
}
