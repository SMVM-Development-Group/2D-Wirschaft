using UnityEngine;

internal static class ParallelGameWindow
{
#if UNITY_WEBGL && !UNITY_EDITOR
    [System.Runtime.InteropServices.DllImport("__Internal")]
    private static extern int VoyageOpenGameWindow();

    [System.Runtime.InteropServices.DllImport("__Internal")]
    private static extern void VoyageCopyRoomCode(string code);
#endif

#if (UNITY_WEBGL || UNITY_STANDALONE_WIN) && !UNITY_EDITOR
    internal static bool IsSupported => true;
#else
    internal static bool IsSupported => false;
#endif

    // PUN and the game scene have one active room per instance.
    internal static string Open()
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        return VoyageOpenGameWindow() != 0
            ? null
            : "Bitte erlaube Pop-ups und versuche es erneut.";
#elif UNITY_STANDALONE_WIN && !UNITY_EDITOR
        try
        {
            using var runningGame = System.Diagnostics.Process.GetCurrentProcess();
            using var newGame = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = runningGame.MainModule.FileName,
                Arguments = "-screen-fullscreen 0 -logFile -",
                UseShellExecute = false
            });
            if (newGame != null) return null;
        }
        catch (System.ComponentModel.Win32Exception error)
        {
            Debug.LogWarning($"Neues Spielfenster konnte nicht geöffnet werden. {error.Message}");
        }
        return "Neues Spielfenster konnte nicht geöffnet werden.";
#else
        return "Auf dieser Plattform ist kein zweites Spielfenster verfügbar.";
#endif
    }

    internal static void CopyRoomCode(string code)
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        VoyageCopyRoomCode(code);
#else
        GUIUtility.systemCopyBuffer = code;
#endif
    }
}
