using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using static IosDevSetup.Services.Terminal.PseudoConsoleNative;

namespace IosDevSetup.Services.Terminal;

/// <summary>
/// One shell running under a Windows pseudo-console. Output is decoded into <see cref="Output"/>; input goes in
/// through <see cref="Write"/>, which only queues it: a writer thread feeds the input pipe in order, so a console
/// that stops reading (its output is full) never blocks the caller. The process is in the given (app-wide) job and
/// in a job of its own, so
/// <see cref="Dispose"/> can end the whole tree even if the shell ignores the closing console.
/// </summary>
public sealed partial class TerminalSession : IDisposable
{
    IntPtr _hpc;
    SafeProcessHandle? _ph;
    bool _waiterRef;
    FileStream? _in, _out;
    readonly ProcessJob _own = new();
    readonly Thread _reader, _waiter, _writer;
    // Unbounded and first-in first-out: keystrokes and pastes reach the shell in the order they were typed.
    readonly BlockingCollection<byte[]> _input = new(new ConcurrentQueue<byte[]>());
    readonly object _lock = new();
    volatile bool _closing;
    bool _disposed;
    int _exitCode;
    volatile bool _exited;
    Action<int>? _handlers;

    public TerminalOutput Output { get; } = new();

    /// <summary>
    /// Raised on a background thread with the process exit code, once the output is all in <see cref="Output"/>.
    /// A handler added after that is called at once with the stored code, so the exit can't be missed.
    /// </summary>
    public event Action<int>? Exited
    {
        add
        {
            if (value == null) return;
            int code;
            lock (_lock)
            {
                if (!_exited) { _handlers += value; return; }
                code = _exitCode;
            }
            value(code);
        }
        remove { lock (_lock) _handlers -= value; }
    }

    /// <summary>True once the process has ended and its output has been read; <see cref="Exited"/> is raised from then on.</summary>
    public bool HasExited => _exited;

    public int? ExitCode { get { lock (_lock) return _exited ? _exitCode : null; } }

    TerminalSession()
    {
        _reader = new Thread(ReadLoop) { IsBackground = true, Name = "terminal-read" };
        _waiter = new Thread(WaitLoop) { IsBackground = true, Name = "terminal-wait" };
        _writer = new Thread(WriteLoop) { IsBackground = true, Name = "terminal-write" };
    }

    public static TerminalSession Start(string fileName, string arguments, string workingDirectory, short cols, short rows, ProcessJob job)
    {
        var s = new TerminalSession();
        try { s.Launch(fileName, arguments, workingDirectory, cols, rows, job); }
        catch { s.Dispose(); throw; }
        return s;
    }

    void Launch(string fileName, string arguments, string workingDirectory, short cols, short rows, ProcessJob job)
    {
        SafeFileHandle? inRead = null, inWrite = null, outRead = null, outWrite = null;
        var attrs = IntPtr.Zero;
        try
        {
            if (!CreatePipe(out inRead, out inWrite, IntPtr.Zero, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!CreatePipe(out outRead, out outWrite, IntPtr.Zero, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
            var hr = CreatePseudoConsole(new COORD { X = cols, Y = rows }, inRead, outWrite, 0, out _hpc);
            if (hr != 0) throw new Win32Exception(hr);

            var size = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
            attrs = Marshal.AllocHGlobal(size);
            if (!InitializeProcThreadAttributeList(attrs, 1, 0, ref size)) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!UpdateProcThreadAttribute(attrs, 0, PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE, _hpc, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error());

            var si = new STARTUPINFOEX { lpAttributeList = attrs };
            si.StartupInfo.cb = Marshal.SizeOf<STARTUPINFOEX>();
            // With null standard handles, so the shell gets the console and not our own (possibly redirected) handles.
            si.StartupInfo.dwFlags = STARTF_USESTDHANDLES;
            var cmd = new StringBuilder("\"" + fileName + "\" " + arguments);
            if (!CreateProcessW(null, cmd, IntPtr.Zero, IntPtr.Zero, false,
                    EXTENDED_STARTUPINFO_PRESENT | CREATE_SUSPENDED | CREATE_UNICODE_ENVIRONMENT,
                    IntPtr.Zero, string.IsNullOrEmpty(workingDirectory) ? null : workingDirectory, ref si, out var pi))
                throw new Win32Exception(Marshal.GetLastWin32Error());

            _ph = new SafeProcessHandle(pi.hProcess, true);
            try
            {
                job.Add(_ph);
                _own.Add(_ph); // nested under the app job: a second job on a process needs the first as its parent
                ResumeThread(pi.hThread);
            }
            catch
            {
                TerminateProcess(pi.hProcess, 1);
                throw;
            }
            finally { CloseHandle(pi.hThread); }

            // The pseudo-console now holds its own ends of the pipes.
            inRead.Dispose(); inRead = null;
            outWrite.Dispose(); outWrite = null;
            _in = new FileStream(inWrite, FileAccess.Write, 1, false); inWrite = null;
            _out = new FileStream(outRead, FileAccess.Read, 1, false); outRead = null;
            // The waiter holds its own reference, so Dispose can always release ours without closing the handle under it.
            _ph.DangerousAddRef(ref _waiterRef);
            _reader.Start();
            _waiter.Start();
            _writer.Start();
        }
        finally
        {
            if (attrs != IntPtr.Zero) { DeleteProcThreadAttributeList(attrs); Marshal.FreeHGlobal(attrs); }
            inRead?.Dispose(); inWrite?.Dispose(); outRead?.Dispose(); outWrite?.Dispose();
        }
    }

    void ReadLoop()
    {
        var buf = new byte[8192];
        try
        {
            while (true)
            {
                var n = _out!.Read(buf, 0, buf.Length);
                if (n <= 0) break;
                if (_closing) continue; // draining so ClosePseudoConsole never waits on us
                if (!Output.Append(buf.AsSpan(0, n)))
                    while (!_closing && !Output.WaitForRoom(TimeSpan.FromMilliseconds(100))) { }
            }
        }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
    }

    void WaitLoop()
    {
        try
        {
            var h = _ph!.DangerousGetHandle();
            WaitForSingleObject(h, INFINITE);
            GetExitCodeProcess(h, out var code);
            // ConPTY keeps the last output back until the console is closed, so close it now and let the reader
            // reach end-of-file; only then is the exit reported, with all output already in Output.
            CloseConsole();
            _reader.Join();
            Action<int>? handlers;
            lock (_lock)
            {
                _exitCode = (int)code;
                _exited = true;
                handlers = _handlers;
                _handlers = null;
            }
            if (handlers != null)
                foreach (Action<int> d in handlers.GetInvocationList())
                    try { d((int)code); } catch { }
        }
        finally { _ph!.DangerousRelease(); }
    }

    void CloseConsole()
    {
        IntPtr hpc;
        lock (_lock) { hpc = _hpc; _hpc = IntPtr.Zero; }
        if (hpc != IntPtr.Zero) ClosePseudoConsole(hpc);
    }

    /// <summary>Queues keystrokes or pasted text for the shell and returns at once; never blocks, whatever the shell
    /// is doing. Ignored once the session is closing.</summary>
    public void Write(string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        try { _input.Add(Encoding.UTF8.GetBytes(text)); }
        catch (InvalidOperationException) { } // closed: Dispose completed the queue
    }

    /// <summary>The only thread that writes the input pipe. A write can block for as long as the console doesn't read
    /// (its output is full); closing the pseudo-console ends that write with an error.</summary>
    void WriteLoop()
    {
        var input = _in!; // set before this thread started
        try
        {
            foreach (var bytes in _input.GetConsumingEnumerable())
            {
                if (_closing) break; // what is still queued is for a shell that is going away
                input.Write(bytes, 0, bytes.Length);
            }
        }
        catch (IOException) { }            // the console has gone
        catch (ObjectDisposedException) { }
    }

    public void Resize(short cols, short rows)
    {
        lock (_lock)
        {
            if (_disposed || _hpc == IntPtr.Zero) return;
            ResizePseudoConsole(_hpc, new COORD { X = cols, Y = rows });
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _closing = true;
        }
        _input.CompleteAdding(); // the writer stops after the write it is in, which closing the console ends
        // Closing the console can block until its output is read, so the reader keeps draining (see ReadLoop).
        CloseConsole();
        if (_ph != null)
        {
            WaitForSingleObject(_ph.DangerousGetHandle(), 2000);
            _own.Terminate(); // ends the shell if it ignored the closing console, and anything it left behind
        }
        if (_reader.IsAlive && Thread.CurrentThread != _reader) _reader.Join(2000);
        if (_waiter.IsAlive && Thread.CurrentThread != _waiter) _waiter.Join(2000);
        _own.Dispose();
        // Not waiting for the writer: a write still in the pipe keeps the handle open until it returns.
        _in?.Dispose();
        if (!_reader.IsAlive) _out?.Dispose();
        _ph?.Dispose(); // the real close waits for the waiter's reference, if it still holds one
    }
}
