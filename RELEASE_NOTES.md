## Koharu Manager 0.6

- **Make a glossary with one button.** **용어집 만들기** (make glossary) in the bundle window reads the source text of every file, picks out names, places, techniques and other proper nouns, decides their translations, checks them and adds them to the bundle's glossary. Terms you already entered are never changed. Terms whose spelling is in doubt are listed in the bundle window; check the ones you want to change.
  - You can also make the glossary in [LinguaGacha](https://github.com/neavo/LinguaGacha): **원문 내보내기** (export source text) writes a text file, and **용어집 불러오기** (import glossary) adds the glossary LinguaGacha exported.
- **Drag and drop.** Drop folders and files onto the bundle window to add them, or drop one file onto the **파일 하나 번역** (translate one file) box on the first screen. In 0.5, dropped files were downloaded instead; this is fixed.
- **Names have changed.** A group of files, called a project (프로젝트) in 0.5, is now a **bundle (번들)**. What 0.5 called a work (작업) is a **project (프로젝트)** again.
- Bundles are saved one by one in a `bundle` folder next to `Koharu-Manager.data`. Those made in 0.5 are moved there on the first start. A bundle is created when you add its first file, and can be deleted from the list on the first screen.
- **Inner windows shrink to fit the program window**, so you no longer have to scroll to reach their buttons. The settings are split into five tabs, and the program window has a minimum size.
- File and folder dialogs remember separate folders for opening and exporting.

To update, close Koharu Manager and extract the ZIP file over the old files. Your projects and settings in `Koharu-Manager.data` are kept.

**New installations:** before the first start, enter the path of `llama-server.exe` in `Koharu-Manager\settings.json`. Fonts, translation models and the FontDNA model are not included. See the README for details.

Licensed under GPL-3.0-only.
