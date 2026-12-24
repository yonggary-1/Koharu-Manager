## Koharu Manager 0.4

- **The buttons that read from and apply to Koharu are now side by side**, next to the close project button. The toolbar has two rows: project, export and settings, then page view and lettering. The settings button (⚙) always stays at the right end of the top row.
- **Messages appear in their own window instead of between the buttons**, so long messages no longer push buttons around.
  - Results and errors: a window in the middle, closed with 확인 (OK), Enter or Esc.
  - Progress: a window at the bottom with a stop button. It closes when the work is done.
  - Short notices disappear after four seconds.
- **Characters such as 큥 no longer come out blank.** When the chosen font has no shape for a character, that text block alone uses Noto Serif KR (Noto Sans KR outside balloons).
- **코하루 프로젝트 열기 → 코하루 연결 (connect to Koharu).** It starts Koharu if it is not running.
- **If the project you opened last was deleted in Koharu**, you are told when Koharu Manager starts.

To update, close Koharu Manager and extract the ZIP file over the old files. Your work and settings in `Koharu-Manager.data` are kept.

**New installations:** before the first start, enter the path of `llama-server.exe` in `Koharu-Manager\settings.json`. Fonts, translation models and the FontDNA model are not included. See the README for details.

Licensed under GPL-3.0-only.
