using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using static IosDevSetup.Services.Terminal.PseudoConsoleNative;

namespace IosDevSetup.Services.Terminal;

/// <summary>
/// A job object whose processes are all killed when the job is closed (or when this app process ends,
/// since the handle is not inheritable and dies with it). Jobs nest (Windows 8+), so a process can be in
/// the app-wide job and in its own session's job too.
/// </summary>
public sealed partial class ProcessJob : IDisposable
{
    static readonly Lazy<ProcessJob> _shared = new(() => new ProcessJob());

    /// <summary>The one job for the app's lifetime; every terminal process is added to it.</summary>
    public static ProcessJob Shared => _shared.Value;

    IntPtr _handle;
    readonly object _lock = new();

    public ProcessJob()
    {
        _handle = CreateJobObjectW(IntPtr.Zero, null);
        if (_handle == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
        if (!SetInformationJobObject(_handle, JobObjectExtendedLimitInformation, ref info, Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>()))
        {
            var err = Marshal.GetLastWin32Error();
            CloseHandle(_handle);
            _handle = IntPtr.Zero;
            throw new Win32Exception(err);
        }
    }

    public void Add(SafeProcessHandle process)
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_handle == IntPtr.Zero, this);
            if (!AssignProcessToJobObject(_handle, process.DangerousGetHandle()))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    /// <summary>Ids of the processes currently in the job (including those in nested jobs).</summary>
    public IReadOnlyList<int> ProcessIds()
    {
        const int capacity = 512;
        var size = 8 + capacity * IntPtr.Size;
        var buf = Marshal.AllocHGlobal(size);
        try
        {
            lock (_lock)
            {
                if (_handle == IntPtr.Zero) return [];
                // A too-small buffer fails with ERROR_MORE_DATA but still fills it; the listed ids are enough.
                QueryInformationJobObject(_handle, JobObjectBasicProcessIdList, buf, size, out _);
            }
            var count = Math.Min(Marshal.ReadInt32(buf, 4), capacity);
            var ids = new List<int>(count);
            for (var i = 0; i < count; i++) ids.Add((int)Marshal.ReadIntPtr(buf, 8 + i * IntPtr.Size));
            return ids;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    /// <summary>Ends every process in the job now.</summary>
    public void Terminate()
    {
        lock (_lock) { if (_handle != IntPtr.Zero) TerminateJobObject(_handle, 1); }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_handle == IntPtr.Zero) return;
            CloseHandle(_handle); // kill-on-close ends whatever is still inside
            _handle = IntPtr.Zero;
        }
    }
}
