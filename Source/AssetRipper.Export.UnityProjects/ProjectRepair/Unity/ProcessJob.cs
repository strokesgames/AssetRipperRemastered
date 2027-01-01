using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Unity;

/// <summary>
/// A job object of Windows, which knows every program that a program starts, also after the ones between them are over.
/// </summary>
/// <remarks>
/// When it is closed, Windows ends all programs in it, unless <see cref="Release"/> was called. That also happens if this program is ended
/// itself.
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed class ProcessJob : IDisposable
{
	private const int BasicProcessIdList = 3;
	private const int ExtendedLimitInformation = 9;

	/// <summary>
	/// The size of <c>JOBOBJECT_EXTENDED_LIMIT_INFORMATION</c> on a system with 64 bits, and where its flags are.
	/// </summary>
	private const int LimitSize = 144;
	private const int LimitFlagsOffset = 16;
	private const int KillOnJobClose = 0x2000;

	private const int MaxProcesses = 1024;

	private nint handle;

	/// <param name="process">The first program. What it started before is not in the job, see <see cref="Add"/>.</param>
	/// <exception cref="Win32Exception">Windows refuses it, for example because the program is over.</exception>
	public ProcessJob(Process process)
	{
		handle = CreateJobObjectW(0, 0);
		if (handle == 0 || !SetFlags(KillOnJobClose) || AssignProcessToJobObject(handle, process.Handle) == 0)
		{
			int error = Marshal.GetLastPInvokeError();
			Dispose();
			throw new Win32Exception(error);
		}
	}

	/// <summary>
	/// Puts another program into the job. If that is not possible, for example because it is over, nothing happens.
	/// </summary>
	public void Add(Process process)
	{
		try
		{
			_ = AssignProcessToJobObject(handle, process.Handle);
		}
		catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
		{
			// It has ended in this moment.
		}
	}

	/// <summary>
	/// The ids of the programs that still run.
	/// </summary>
	public IReadOnlyList<int> GetProcesses()
	{
		// Two numbers with 32 bits come first: how many programs there are and how many ids follow.
		nuint[] list = new nuint[1 + MaxProcesses];
		if (handle == 0 || QueryInformationJobObject(handle, BasicProcessIdList, list, (uint)(list.Length * nuint.Size), 0) == 0)
		{
			return [];
		}
		int count = (int)(list[0] >> 32);
		return [.. list.Skip(1).Take(count).Select(id => (int)id)];
	}

	/// <summary>
	/// Lets the programs that still run go on after the job is closed.
	/// </summary>
	public void Release()
	{
		SetFlags(0);
	}

	/// <summary>
	/// Ends all programs of the job.
	/// </summary>
	public void Dispose()
	{
		if (handle != 0)
		{
			_ = CloseHandle(handle);
			handle = 0;
		}
	}

	private bool SetFlags(int flags)
	{
		byte[] limits = new byte[LimitSize];
		BitConverter.TryWriteBytes(limits.AsSpan(LimitFlagsOffset), flags);
		return handle != 0 && SetInformationJobObject(handle, ExtendedLimitInformation, limits, LimitSize) != 0;
	}

	// Generated code for these calls needs a project that allows unsafe code. All arguments have the same form in Windows, so there is nothing to generate.
#pragma warning disable SYSLIB1054
	[DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
	private static extern nint CreateJobObjectW(nint attributes, nint name);

	[DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
	private static extern int SetInformationJobObject(nint job, int informationClass, byte[] information, uint length);

	[DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
	private static extern int AssignProcessToJobObject(nint job, nint process);

	[DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
	private static extern int QueryInformationJobObject(nint job, int informationClass, [Out] nuint[] information, uint length, nint returnedLength);

	[DllImport("kernel32.dll", ExactSpelling = true)]
	private static extern int CloseHandle(nint handle);
#pragma warning restore SYSLIB1054
}
