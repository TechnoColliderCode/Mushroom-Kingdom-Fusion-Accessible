using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace MKFusionAccessibility;

internal static class Speech
{
    private enum Kind { None, Nvda, UniversalSpeech, Sapi }

    private static Kind _kind = Kind.None;
    private static string _backendName = "none";

    public static string BackendName => _backendName;

    // --- NVDA controller client ---
    private static IntPtr _nvdaHandle;
    private static NvdaTest? _nvdaTest;
    private static NvdaSpeak? _nvdaSpeak;
    private static NvdaCancel? _nvdaCancel;

    // --- UniversalSpeech ---
    private static IntPtr _usHandle;
    private static UsSay? _usSay;
    private static UsStop? _usStop;
    private static UsSetValue? _usSetValue;

    // --- SAPI ---
    private static System.Speech.Synthesis.SpeechSynthesizer? _sapi;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvdaTest();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvdaSpeak([MarshalAs(UnmanagedType.LPWStr)] string text);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvdaCancel();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int UsSay([MarshalAs(UnmanagedType.LPWStr)] string text, int interrupt);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int UsStop();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int UsSetValue(int what, int value);

    private readonly record struct SpeakItem(string Text, bool Interrupt);

    private static BlockingCollection<SpeakItem>? _queue;
    private static Thread? _worker;

    public static void Initialize()
    {
        // Prefer NVDA controller client when NVDA is actually running: most reliable.
        if (TryInitNvda())
        {
            _kind = Kind.Nvda;
            _backendName = "NVDA controller client";
        }
        else if (TryInitUniversalSpeech())
        {
            _kind = Kind.UniversalSpeech;
            _backendName = "UniversalSpeech (NVDA/JAWS/SAPI bridge)";
        }
        else if (TryInitSapi())
        {
            _kind = Kind.Sapi;
            _backendName = "Windows SAPI (System.Speech)";
        }
        else
        {
            _kind = Kind.None;
            _backendName = "none - no speech output available";
        }

        _queue = new BlockingCollection<SpeakItem>();
        _worker = new Thread(WorkerLoop) { IsBackground = true, Name = "SpeechWorker" };
        _worker.Start();
    }

    public static void Say(string text, bool interrupt = true)
    {
        if (_kind == Kind.None || _queue == null || string.IsNullOrWhiteSpace(text)) return;

        if (interrupt)
            while (_queue.TryTake(out _)) { }

        try { _queue.Add(new SpeakItem(text, interrupt)); }
        catch (InvalidOperationException) { /* shutting down */ }
    }

    public static void Shutdown()
    {
        try { _queue?.CompleteAdding(); } catch { }
        try { _nvdaCancel?.Invoke(); } catch { }
        try { _usStop?.Invoke(); } catch { }
        try { _sapi?.SpeakAsyncCancelAll(); } catch { }
    }

    private static void WorkerLoop()
    {
        foreach (var item in _queue!.GetConsumingEnumerable())
        {
            try { DoSay(item); }
            catch (Exception ex) { Console.Error.WriteLine("[speech] " + ex.Message); }
        }
    }

    private static void DoSay(in SpeakItem item)
    {
        switch (_kind)
        {
            case Kind.Nvda:
                if (item.Interrupt) _nvdaCancel!.Invoke();
                _nvdaSpeak!.Invoke(item.Text);
                break;

            case Kind.UniversalSpeech:
                _usSay!.Invoke(item.Text, item.Interrupt ? 1 : 0);
                break;

            case Kind.Sapi:
                if (item.Interrupt) _sapi!.SpeakAsyncCancelAll();
                _sapi!.SpeakAsync(item.Text);
                break;
        }
    }

    private static bool TryInitNvda()
    {
        string baseDir = AppContext.BaseDirectory;
        var candidates = new List<string>();

        foreach (var name in new[] { "nvdaControllerClient64.dll", "nvdaControllerClient.dll" })
        {
            candidates.Add(Path.Combine(baseDir, name));
            candidates.Add(Path.Combine(baseDir, "x64", name));
            foreach (var env in new[] { "ProgramFiles", "ProgramFiles(x86)" })
            {
                string? dir = Environment.GetEnvironmentVariable(env);
                if (!string.IsNullOrEmpty(dir))
                    candidates.Add(Path.Combine(dir, "NVDA", name));
            }
        }

        IntPtr handle = IntPtr.Zero;
        foreach (var path in candidates)
            if (File.Exists(path) && NativeLibrary.TryLoad(path, out handle)) break;

        if (handle == IntPtr.Zero) return false; // nothing to load

        if (!NativeLibrary.TryGetExport(handle, "nvdaController_testIfRunning", out var testPtr) ||
            !NativeLibrary.TryGetExport(handle, "nvdaController_speakText", out var speakPtr) ||
            !NativeLibrary.TryGetExport(handle, "nvdaController_cancelSpeech", out var cancelPtr))
        {
            NativeLibrary.Free(handle);
            return false;
        }

        var test = Marshal.GetDelegateForFunctionPointer<NvdaTest>(testPtr);
        if (test() != 0) // non-zero => NVDA not running
        {
            NativeLibrary.Free(handle);
            return false;
        }

        _nvdaTest = test;
        _nvdaSpeak = Marshal.GetDelegateForFunctionPointer<NvdaSpeak>(speakPtr);
        _nvdaCancel = Marshal.GetDelegateForFunctionPointer<NvdaCancel>(cancelPtr);
        _nvdaHandle = handle;
        return true;
    }

    private static bool TryInitUniversalSpeech()
    {
        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "UniversalSpeech.dll"),
            Path.Combine(AppContext.BaseDirectory, "lib", "UniversalSpeech.dll"),
        };

        IntPtr handle = IntPtr.Zero;
        foreach (var path in candidates)
            if (File.Exists(path) && NativeLibrary.TryLoad(path, out handle)) break;

        if (handle == IntPtr.Zero && !NativeLibrary.TryLoad("UniversalSpeech.dll", out handle))
            return false;

        // Unicode entry point is exported as "speechSay" (wchar_t*), ANSI fallback is "speechSayA".
        if (!NativeLibrary.TryGetExport(handle, "speechSay", out var sayPtr) &&
            !NativeLibrary.TryGetExport(handle, "speechSayW", out sayPtr))
        {
            NativeLibrary.Free(handle);
            return false;
        }

        if (!NativeLibrary.TryGetExport(handle, "speechStop", out var stopPtr))
        {
            NativeLibrary.Free(handle);
            return false;
        }

        _usSay = Marshal.GetDelegateForFunctionPointer<UsSay>(sayPtr);
        _usStop = Marshal.GetDelegateForFunctionPointer<UsStop>(stopPtr);
        _usHandle = handle;

        if (NativeLibrary.TryGetExport(handle, "speechSetValue", out var setPtr))
        {
            _usSetValue = Marshal.GetDelegateForFunctionPointer<UsSetValue>(setPtr);
            try { _usSetValue(0xFFFF /* SP_ENABLE_NATIVE_SPEECH */, 1); } // fall back to SAPI if no reader
            catch { }
        }

        return true;
    }

    private static bool TryInitSapi()
    {
        try
        {
            _sapi = new System.Speech.Synthesis.SpeechSynthesizer();
            _sapi.SetOutputToDefaultAudioDevice();
            return true;
        }
        catch
        {
            _sapi = null;
            return false;
        }
    }
}
