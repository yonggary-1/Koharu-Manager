## Koharu Manager 0.2

- **Vertical text is chosen automatically.** For blocks drawn tall in the original, horizontal and vertical layouts are compared. Vertical is used when it leaves fewer line breaks or allows larger letters. Exclamations and cries in tall blocks are always vertical.
- **Vertical text grows up to the size of the original lettering**, as long as each whole column fits inside the balloon.
- **Blocks on which all models agree are no longer hidden.** They are folded into a single row that keeps the skip, direction and zoom buttons.
- The README now explains what is done by Koharu, what comes from CarrotMangaTranslator, and which of the two you need.
- The settings window (⚙) now shows the copyright, license and CarrotMangaTranslator credit and source code address, with buttons that show the full license and the third-party notices.

To update, close Koharu Manager and extract the ZIP file over the old files. Your work in `Koharu-Manager.data` is kept, and so is the path of `llama-server.exe` stored in it. Lettering is recalculated the next time you view or apply a page; use the direction button on a block to change it back.

**New installations:** before the first start, enter the path of `llama-server.exe` in `Koharu-Manager\settings.json`. Fonts, translation models and the FontDNA model are not included. See the README for details.

Licensed under GPL-3.0-only.
