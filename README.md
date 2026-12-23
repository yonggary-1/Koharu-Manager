English | [한국어](README.ko.md)

# Koharu Manager

Koharu Manager is a companion program for [Koharu](https://github.com/koharu-rs/koharu), the manga translation app. It was made to get better Korean lettering and translations out of Koharu: it translates each page with up to three local models, lets you pick the best line for every speech balloon, and works out the font size, line breaks and text direction itself, so that Korean text does not shrink to an unreadable size in the tall, narrow balloons drawn for vertical Japanese.

The user interface is in Korean, and the translation prompts are written for Japanese-to-Korean translation.

## Features

- **Compare up to three models.** Every text block shows the candidates side by side. Pick one or type your own.
- **One-button batch.** Text detection, OCR, text removal and translation run in order.
- **Lettering calculated outside Koharu.** Words are split before the text is made smaller, dialogue on a page is kept at a similar size, wide balloons are filled, and narrow ones switch to vertical text. You can also switch each block by hand.
- **Font matching.** Chooses an installed Korean font that resembles the original lettering, using the optional FontDNA model or the font chooser of an installed CarrotMangaTranslator.
- **Glyph width and letter spacing** measured from the original text.
- **Glossary and notes for each work**, automatic name consistency, sound effect skipping, and find and replace.
- **Fix missed text.** Rescan a page with a different detection threshold, or draw a box around text that Koharu missed.
- **Export** to JPG files, a folder or a ZIP file.

## Requirements

- Windows 10 or 11, 64-bit (developed and tested on Windows 11)
- [Koharu](https://github.com/koharu-rs/koharu) (tested with 0.127.3)
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) (x64)
- Microsoft Edge WebView2 Runtime (already part of Windows 11)
- `llama-server.exe` from [llama.cpp](https://github.com/ggml-org/llama.cpp/releases)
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
3. Click **Koharu 읽기** (read from Koharu).
4. Click **일괄 번역** (translate all). Blocks are detected and read first if needed.
5. Choose a translation for each block, or type your own.
6. Click **반영** (apply) to write everything back into the Koharu project, or **JPG 내보내기** (export JPG) to apply and export.

Do not press Koharu's own Run button afterwards. It creates the blocks again, and they will no longer match the ones in Koharu Manager.

Settings and all work are stored in one file, `Koharu-Manager.data`, next to the program. If you used the program under its earlier name, KoharuPick, `KoharuPick.data` is copied on the first start and the original is left as it is.

## Building from source

Install the .NET 8 SDK and run this in PowerShell:

```powershell
.\publish.ps1
```

The package is written to `out\Koharu-Manager-win-x64.zip`. `.\publish.ps1 -KoharuDir <folder>` also installs it into a Koharu folder.

## License

Koharu Manager is licensed under the [GNU General Public License, version 3 only](LICENSE).

The lettering calculation is adapted from [CarrotMangaTranslator](https://github.com/ucx0204/CarrotMangaTranslator) 3.11.1 (GPL-3.0-only) and has been modified since December 15, 2026. See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for this and other third-party work.

Koharu Manager is an independent project and is not affiliated with Koharu or CarrotMangaTranslator. Use it only with works you have the right to translate.
