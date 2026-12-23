namespace KoharuManager.App;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        // 설치 확인: Koharu가 설치된 폴더(koharu.exe가 있는 곳)에서 실행해야 한다
        var exeDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
        if (!File.Exists(Path.Combine(exeDir, "koharu.exe")))
        {
            MessageBox.Show(
                "Koharu Manager는 Koharu가 설치된 폴더(koharu.exe가 있는 폴더)에서 실행해야 합니다.\n\n" +
                $"지금 위치: {exeDir}\n\n" +
                "Koharu-Manager.exe를 koharu.exe가 있는 폴더로 옮긴 뒤 다시 실행하세요.\n프로그램을 끝냅니다.",
                "Koharu Manager - 설치 위치가 다름", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        Application.Run(new MainForm(exeDir));
    }
}
