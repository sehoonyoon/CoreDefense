using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// [기말] 실행 파일 만들기 — 메뉴 또는 명령줄(배치 모드)에서 호출합니다
///
///   메뉴    : CoreDefense → Windows 빌드 / Mac 빌드
///   명령줄  : Unity -batchmode -quit -projectPath Client -executeMethod BuildScript.BuildAll
///
///   결과 : CoreDefense/Build/Windows/CoreDefense.exe
///          CoreDefense/Build/Mac/CoreDefense.app
///
/// ★ 창 모드 1280x720 으로 만듭니다
///   교수님 PC 한 대에서 클라이언트 2개를 나란히 띄워 플레이해야 하기 때문입니다.
///   전체 화면이면 두 번째 창이 첫 번째를 가립니다.
///
/// Assets/Editor 폴더 안이라서 게임 실행 파일에는 들어가지 않습니다.
/// </summary>
public static class BuildScript
{
    private static readonly string[] Scenes = { "Assets/Scenes/Main.unity" };

    [MenuItem("CoreDefense/Windows 빌드")]
    public static void BuildWindows() => Build(BuildTarget.StandaloneWindows64, "../Build/Windows/CoreDefense.exe");

    [MenuItem("CoreDefense/Mac 빌드")]
    public static void BuildMac() => Build(BuildTarget.StandaloneOSX, "../Build/Mac/CoreDefense.app");

    /// <summary>배치 모드용 — Mac(확인용) 다음 Windows(제출용)</summary>
    public static void BuildAll()
    {
        BuildMac();
        BuildWindows();
    }

    private static void Build(BuildTarget target, string path)
    {
        PlayerSettings.productName       = "CoreDefense";
        PlayerSettings.fullScreenMode    = FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth  = 1280;
        PlayerSettings.defaultScreenHeight = 720;
        PlayerSettings.resizableWindow   = true;
        PlayerSettings.runInBackground   = true;     // 뒤에 있는 창도 계속 통신
        PlayerSettings.forceSingleInstance = false;  // 같은 PC 에서 2개 실행 허용

        var options = new BuildPlayerOptions
        {
            scenes           = Scenes,
            locationPathName = path,
            target           = target,
            options          = BuildOptions.None,
        };

        BuildReport report = BuildPipeline.BuildPlayer(options);
        BuildSummary s = report.summary;

        Debug.Log($"[빌드] {target} → {s.result} · 오류 {s.totalErrors} · 경고 {s.totalWarnings} · " +
                  $"{s.totalSize / (1024 * 1024)}MB · {s.totalTime.TotalSeconds:F0}초 · {path}");

        if (s.result != BuildResult.Succeeded && Application.isBatchMode)
            EditorApplication.Exit(1);
    }
}
