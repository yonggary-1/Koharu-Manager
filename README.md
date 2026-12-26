English | [한국어](README.ko.md)

# Koharu Manager

Koharu Manager is a companion program for [Koharu](https://github.com/koharu-rs/koharu), the manga translation app. It was made to get better Korean lettering and translations out of Koharu: it translates each page with up to three local models, lets you pick the best line for every speech balloon, and works out the font size, line breaks and text direction itself, so that Korean text does not shrink to an unreadable size in the tall, narrow balloons drawn for vertical Japanese.

It builds on two programs: Koharu does the image work, and the lettering method comes from [CarrotMangaTranslator](https://github.com/ucx0204/CarrotMangaTranslator). See [How it uses Koharu and CarrotMangaTranslator](#how-it-uses-koharu-and-carrotmangatranslator).

The user interface is in Korean, and the translation prompts are written for Japanese-to-Korean translation.

## Features

- **Compare up to three models.** Every text block shows the candidates side by side. Pick one or type your own. Blocks on which all models agree are folded into a single row.
- **One-button batch.** Text detection, OCR, text removal and translation run in order.
- **Lettering calculated outside Koharu.** Words are split before the text is made smaller, dialogue on a page is kept at a similar size, wide balloons are filled, and blocks drawn tall in the original switch to vertical text when that means fewer line breaks or larger letters. Exclamations and cries in tall blocks are always vertical. Vertical text is made as large as the balloon allows and centered where the original text was. You can also switch each block, or a whole page at once, by hand.
- **Font matching.** Chooses an installed Korean font that resembles the original lettering, using the optional FontDNA model or the font chooser of an installed CarrotMangaTranslator.
- **Glyph width and letter spacing** measured from the original text.
- **Bundles and batch runs**: add folders, archives and PDFs to a bundle. For each one, Koharu Manager creates a Koharu project, translates it, saves it and moves on to the next. The bundle's glossary applies to every file in it, and can be made from the source text with one button.
- **Translate one file**: pick an archive, PDF or image. Koharu Manager creates the Koharu project, translates it and opens the selection screen.
- **Glossary and notes for each work**, automatic name consistency, sound effect skipping, and find and replace. Blocks that contain only punctuation are not translated unless you press **문장기호 번역**, which replaces the marks with ones used in Korean.
- **Fix missed text.** Rescan a page with a different detection threshold, or draw a box around text that Koharu missed.
- **Export** to JPG files, a folder or a ZIP file. If the original archive has several subfolders, the pages go back into the same folders.

## How it uses Koharu and CarrotMangaTranslator

| | Koharu | CarrotMangaTranslator |
|---|---|---|
| Needed? | Yes. It must be running with a project open. | No. Install it only if you want its font chooser. |
| What it does here | Text detection, OCR, text removal, drawing the finished page and exporting it | Source of the lettering method; optionally chooses fonts |
| How it is used | Through Koharu's local MCP server. Results are written into the open Koharu project. Rescanning also operates Koharu's own window. | The lettering method is ported to C# and built into this program. The font chooser and its fonts are read from your own installation. |

**Koharu Manager itself** runs the translation models through `llama-server`, keeps the candidates and your choices, and calculates font size, line breaks, text direction, glyph width and letter spacing.

### Features taken from CarrotMangaTranslator

| CarrotMangaTranslator feature | How it is used here | Where you see it |
|---|---|---|
| Line breaking: fewest split words first, then no single-letter lines, then even line lengths | Ported to C# and modified | Every **식자** (lettering) setting except Koharu |
| Line widths that follow the shape of the balloon | Ported and modified | Same |
| Font size search: the largest size that fits, going down to 80% to avoid splitting a word | Ported and modified | 당근 100%, 당근 80%, and as the starting point of the recommended setting |
| Matching the size of dialogue on a page | Ported in a simplified form | 당근 100%, 당근 80% |
| Font chooser (`font-editorial`), an AI model that picks a font and weight for each block | Not included. The copy in your own installation is started as a separate program. | 당근 판단 in the **글꼴** (font) box |
| 21 Korean fonts | Not included. Only their names are listed here; the files are read from your own installation. | Font section of the settings (⚙), which can install them for your Windows account |

The recommended setting has its own page-wide size matching, balloon filling and automatic vertical text. These, and the matching of glyph width and letter spacing, are not from CarrotMangaTranslator. Its text detection, OCR, text removal, translation and user interface are not used.

The font chooser needs an installation whose font model has already been downloaded. That folder is only read, never changed.

## Requirements

- Windows 10 or 11, 64-bit (developed and tested on Windows 11)
- [Koharu](https://github.com/koharu-rs/koharu) (tested with 0.127.3)
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) (x64)
- Microsoft Edge WebView2 Runtime (already part of Windows 11)
- `llama-server.exe` from [llama.cpp](https://github.com/ggml-org/llama.cpp/releases)
- Optional: [CarrotMangaTranslator](https://github.com/ucx0204/CarrotMangaTranslator), only for its font chooser
- At least one translation model in GGUF format, and a GPU with enough memory for it. Models downloaded by Koharu, LM Studio, Ollama or Lemonade are found automatically.
- Rescanning needs the Korean text recognition feature of Windows and Koharu's interface set to Korean.

## Installation

1. Download `Koharu-Manager-win-x64.zip` from the Releases page and extract it into the Koharu folder, the one that contains `koharu.exe`.
2. **Before the first start**, open `Koharu-Manager\settings.json` and enter the path of `llama-server.exe`. Write each backslash twice:

   ```json
   "llamaServer": "C:\\llama.cpp\\llama-server.exe",
   ```

   This file is read only once, when `Koharu-Manager.data` is created. To change the path later, close the program and edit `settings.json` inside `Koharu-Manager.data`, which is an ordinary ZIP file.
3. Optional: for font matching with FontDNA, download the ONNX model from [ClosedBrain/FontDNA-V2](https://huggingface.co/ClosedBrain/FontDNA-V2) and save it as `Koharu-Manager-models\glyphdna.onnx`.

### Fonts

Fonts are not included. The default font set uses THE명품명조2B (`CREMA_MYUNGJO2B.ttf`) and Seoul Namsan (`SeoulNamsanB.ttf`), which must be installed for all users in `C:\Windows\Fonts`. If you do not have them, choose another set in the **글꼴** (font) box, or choose **Koharu** in the **식자** (lettering) box to leave the lettering to Koharu.

## Usage

1. Start Koharu and open a project.
2. Start `Koharu-Manager.exe` and choose up to three translation models in the settings (⚙).
3. Click **코하루 연결** (connect to Koharu). If Koharu is not running, this starts it; open a project there and click the button again.
4. Click **일괄 번역** (translate all). Blocks are detected and read first if needed.
5. Choose a translation for each block, or type your own.
6. Click **코하루에 반영** (apply to Koharu) to write everything back into the Koharu project, or **JPG 내보내기** (export JPG) to apply and export.

If you change the original text, translation, writing direction or frames in Koharu, or add or remove blocks there, click **코하루에서 읽어오기** (read from Koharu). Only the changes are brought in, and only blocks without a translation are translated. If a translation was changed differently on both sides, you are asked which one to use. Until then, viewing or applying a page does not overwrite text or writing direction you changed in Koharu. Fonts and letter sizes are not brought in, because Koharu Manager decides them.

### Translating several files in a row

1. On the first screen, click **새 번들** (new bundle) then drag your comics onto the window, or add them with **폴더 추가** (add folder) or **파일 추가** (add files). Each folder of images, archive or PDF becomes one Koharu project. The bundle is created when you add the first file.
2. Click **용어집 만들기** (make glossary). It picks out names, places, techniques and other proper nouns from the source text of every file, decides their translations, checks them and adds them to the bundle's glossary.
   - Files that have not been read yet go through text detection and OCR in Koharu first, and Koharu is closed once they are read. The first translation model chosen in the settings makes the glossary.
   - Only terms that appear on at least two lines are added. Terms you already entered are never changed. Terms whose spelling is in doubt are listed in the bundle window; check the ones you want to change.
   - You can also type or edit the glossary and notes yourself.
3. You can also make the glossary in [LinguaGacha](https://github.com/neavo/LinguaGacha), which is installed separately.
   - **원문 내보내기** (export source text) saves the source text of every file in the bundle as one text file.
   - In LinguaGacha, make a glossary from that file and export it.
   - **용어집 불러오기** (import glossary) adds the exported `.json` to the bundle's glossary. If a term you already entered has a different translation, you are asked whether to replace it.
4. Click **배치 실행** (run batch). For each file, a Koharu project is created, translated and written. Koharu is closed and started again along the way, and closed at the end, so do not use it meanwhile. A file is skipped if a Koharu project with the same name already exists where it would be saved.
   - Projects (`.khr`) are saved in Koharu's `projects` folder. To save them elsewhere, choose a folder in **설정 (⚙) → 저장 폴더** (settings, save folder); each bundle gets a folder with its name inside it. Network drives are not supported. When you move or copy a project, close Koharu first and keep the `.khr` and `.khr-wal` files together.
5. Click **열기** (open) next to a finished file to choose its translations.

To translate a single file, click the box under **파일 하나 번역** (translate one file) on the first screen to choose a file, or drag a file onto it, then click **번역** (translate).

### Switching projects and saving

To switch projects, click **프로젝트 닫기** (close project), open the other project in Koharu and click **코하루 연결**. Your work is saved and continues when you open the project again.

Do not press Koharu's own Run button after translating. It creates the blocks again, and they will no longer match the ones in Koharu Manager.

Settings and all work are stored in one file, `Koharu-Manager.data`, next to the program. Each bundle is stored as a file in the `bundle` folder beside it. If you used the program under its earlier name, KoharuPick, `KoharuPick.data` is copied on the first start and the original is left as it is.

## Building from source

Install the .NET 8 SDK and run this in PowerShell:

```powershell
.\publish.ps1
```

The package is written to `out\Koharu-Manager-win-x64.zip`. `.\publish.ps1 -KoharuDir <folder>` also installs it into a Koharu folder.

## License

Copyright (C) 2026 yonggary-1

Koharu Manager is free software: you can redistribute it and modify it under the terms of the [GNU General Public License, version 3 only](LICENSE) (GPL-3.0-only). It is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.

The lettering calculation is adapted from [CarrotMangaTranslator](https://github.com/ucx0204/CarrotMangaTranslator) 3.11.1 (GPL-3.0-only) and has been modified since December 15, 2026. See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for this and other third-party work.

Koharu Manager is an independent project and is not affiliated with Koharu or CarrotMangaTranslator. Use it only with works you have the right to translate.
