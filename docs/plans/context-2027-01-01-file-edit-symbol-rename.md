## goal 2027-01-01 21:40
file_edit's rename action is text-only, so renaming a .NET symbol through file_edit does not update its references in the solution. Route .NET renames through the bridge's Roslyn renameSymbol, with the position found by listing the file's code elements.

