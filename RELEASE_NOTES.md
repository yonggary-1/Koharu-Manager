## Koharu Manager 0.3

- **Read from Koharu (코하루에서 읽어오기)** brings original text, translations, writing direction, frames and added or removed blocks that you changed in Koharu into your current work, then translates only blocks without a translation. Line breaks made by the lettering are taken out; line breaks you typed are kept. It replaces the old "read the original again and translate" button.
- If a translation was changed differently on both sides, you choose which one to use for each block. Work made with 0.2 or earlier has no record of what was written, so the first time you are asked about every block whose text differs.
- **Changes made in Koharu are no longer overwritten.** Viewing, applying and exporting leave changes that you have not read in yet as they are and tell you how many there are. This works once there is a record, that is, after the first time you read from or apply to Koharu.
- **Close project (프로젝트 닫기)** saves your work and returns to the start screen. While no project is open, 코하루 프로젝트 열기 (open the Koharu project) is shown in its place.
- **Buttons now say which way the data goes:** Koharu 읽기 → 코하루 프로젝트 열기 (open the Koharu project), 반영 → 코하루에 반영 (apply to Koharu), 원문 다시 읽어 번역 → 코하루에서 읽어오기 (read from Koharu).

To update, close Koharu Manager and extract the ZIP file over the old files. Your work and settings in `Koharu-Manager.data` are kept. If you have changed text in Koharu, click **코하루에서 읽어오기** after opening the project, before viewing translated pages or applying.

**New installations:** before the first start, enter the path of `llama-server.exe` in `Koharu-Manager\settings.json`. Fonts, translation models and the FontDNA model are not included. See the README for details.

Licensed under GPL-3.0-only.
