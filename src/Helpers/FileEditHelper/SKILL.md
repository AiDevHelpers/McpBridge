---
name: file-edit-rules
description: file_edit needs root, filePath, oldText and newText with editAction apply; a Could-not-reach-Visual-Studio error means a closed or hung instance.
---
# File edit rules

- `apply` needs `root`, `filePath`, `oldText` and `newText`. `insert` needs `filePath`, `anchor` and `content`, and the anchor must exist in the file.
- "Could not reach Visual Studio instance <pid>" means that instance is closed or hung. Do not retry against it. Check the live process list before any reopen.
- Use file_edit for code edits; the built-in Edit and Write tools are not used for code.
- Use file_read (tool FileRead) to read a text file: numbered lines for startLine..endLine, with the whole-file sha256 and line count. It is read-only and refuses undecodable files.
- If file_edit fails for another reason, log it in the dogfood gaps table and use the fallback named in the rules; do not fall back silently.
