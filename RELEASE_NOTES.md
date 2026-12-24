## Koharu Manager 0.5

- **Projects and batch runs.** Create a project and add folders, archives (ZIP, CBZ, RAR, CBR), PDFs or images. **배치 실행** (run batch) goes through them one by one: it creates a Koharu project named after the folder or file, detects and reads the text, removes it, translates, writes the result into Koharu and moves on. Koharu is closed at the end.
  - The project's glossary and notes apply to every file in it, so one long work no longer has to be a single huge file. Names decided while translating one file are used in the next ones too.
  - A file that fails is skipped with the reason shown. If you stop, the next run continues with the files that are left.
  - Koharu is closed and started again between files. Do not use it while a batch is running.
- **Translate one file.** Pick a file on the first screen; Koharu Manager creates the Koharu project, translates it and opens the selection screen.
- **What used to be called a project is now a work (작업).** A project (프로젝트) is a group of files.
- **모두 세로로 / 모두 가로로 (all vertical / all horizontal)** switch the writing direction of the whole page. Click again to go back to automatic.
- **Progress, results and notices share one small window** at the bottom right. It does not cover the page or take over the keyboard.
- The version number is shown in the title bar.

To update, close Koharu Manager and extract the ZIP file over the old files. Your work and settings in `Koharu-Manager.data` are kept.

**New installations:** before the first start, enter the path of `llama-server.exe` in `Koharu-Manager\settings.json`. Fonts, translation models and the FontDNA model are not included. See the README for details.

Licensed under GPL-3.0-only.
