## Koharu Manager 0.8

- **Exports keep the subfolders of the original archive.** Koharu drops the folders inside an archive and exports everything into one folder. If the archive has more than one folder, pages are now written into the same folders as in the original.
  - This works for ZIP, CBZ, RAR and CBR, and for all three ways of saving (no folder, new folder, ZIP). When pages are split into folders, `-1` is no longer added to file names just because they repeat in another folder.
  - It also works for projects that are already translated. You are asked for the original archive if it is no longer where it was, or if the program does not know which file the project came from and some pages have the same name. If it does not know and no names repeat, everything goes into one folder without asking.
  - If the number, names or order of the pages do not match the original, everything is exported into one folder as before, and you are told so. If an archive you picked yourself does not match, nothing is exported and you are told why. Projects made in 0.8 with a batch run or from a single file record the folders when they are made. Pages added later in Koharu are placed outside the subfolders.
  - With no new folder or ZIP, you are asked first if one of the subfolders already contains files, because files with the same name are replaced.
- **You can choose the folder where projects are saved**, under Settings (⚙) → **저장 폴더** (save folder).
  - A bundle is saved in a folder with the bundle's name inside the folder you choose. A single file is saved directly in it. If you choose nothing, projects go to Koharu's `projects` folder as before.
  - This applies only to new projects; existing ones are not moved. Network drives cannot be used.
  - A bundle's project that was moved to the save folder or a folder directly inside it is found and opened, as long as the file name is the same. If the drive that holds a bundle's project is not connected, you are told to connect it.

### Changes from 0.7 (0.7 was not published on GitHub)

- **Vertical text is placed and sized correctly.**
  - Vertical text is centered where the original text was. In 0.6 it could sit to one side or outside the balloon when the balloon had a tail or an uneven shape.
  - Size is decided separately from position, and the text is made as large as the balloon allows. It never gets smaller than in 0.6.
  - Koharu no longer breaks vertical text that was sent as one line into several lines.
  - When only one side of the text in a balloon was detected, the translation is placed only where that text was, so it no longer covers the original text that was missed.
- **Blocks that contain only punctuation ("……", "！？" and so on) are no longer translated by default**, and the original drawing is kept. Press **문장기호 번역** (translate punctuation) at the top to replace the marks with ones used in Korean, and press it again to leave them out. No translation model is used for this.
- The program now has an icon.
- A long font name no longer pushes the buttons in the top rows onto another line.

To apply the changes to vertical text and punctuation to a project made with 0.6, press **코하루에 반영** (apply to Koharu) again. If you edited text or positions in Koharu by hand, bring them in first with **코하루에서 읽어오기** (read from Koharu). Punctuation blocks that were applied earlier go back to the original drawing at this point.

To update, close Koharu Manager and extract the ZIP file over the old files. Your projects and settings in `Koharu-Manager.data` are kept.

**New installations:** before the first start, enter the path of `llama-server.exe` in `Koharu-Manager\settings.json`. Fonts, translation models and the FontDNA model are not included. See the README for details.

Licensed under GPL-3.0-only.
