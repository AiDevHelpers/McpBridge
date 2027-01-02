import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";

// Parity ratchet: every action the Visual Studio bridge serves must be handled by ideActions.ts, or be listed
// here with the plan unit that will add it (or with "unsupported" and a reason). A unit removes its entries
// from `planned` when it lands. The lists come from the source files, so a new VS action fails this test
// until it is placed here.
// The dispatch is split across partial files: IdeActions.cs and PlanActions.cs hold the action names.
const vsDispatchFiles = ["IdeActions.cs", "PlanActions.cs"];
const vsSource = vsDispatchFiles
    .map((file) => readFileSync(new URL(`../../../../../../external/IdeHelpers/src/AiDevHelpers.IdeHelpers.Vs/${file}`, import.meta.url), "utf8"))
    .join("\n");
const vsCodeSource = readFileSync(new URL("./ideActions.ts", import.meta.url), "utf8");

// Mode values inside the C# dispatch (not actions).
const NOT_ACTIONS = new Set(["always", "equal", "multiple", "greaterOrEqual", "health"]);

const vsActions = [...vsSource.matchAll(/^\s*"([A-Za-z]+)"\s*=>/gm)]
    .map((m) => m[1])
    .filter((name) => !NOT_ACTIONS.has(name));
const vsCodeActions = new Set([...vsCodeSource.matchAll(/case "([A-Za-z]+)"/g)].map((m) => m[1]));

// Name -> plan unit that adds it.
const planned: Record<string, string> = {
    // Unit 1: breakpoint control
    // Unit 4: documents and close solution
    // Unit 5: text search
    // Separate helper plan (answer 1): Roslyn edit tools, C# engines VS Code cannot host
    editMethod: "helper", threadParameter: "helper", addEnumMember: "helper", editEnumMember: "helper",
    editType: "helper", generateConstructor: "helper", implementMembers: "helper", addType: "helper",
    addInterfaceMember: "helper", changeSignature: "helper", addMethod: "helper", addOverload: "helper",
    deleteMember: "helper", deleteType: "helper", listUnused: "helper", renameNamespace: "helper",
    moveType: "helper", addMember: "helper", editMember: "helper", tddAddTest: "helper", tddUpdateTest: "helper",
    findSymbol: "helper",
};

// Name -> reason it will not be in VS Code (kept out of scope by the plan answers or the platform).
const unsupported: Record<string, string> = {
    quitInstance: "Quit is Visual Studio only: VS Code closes from its own window (ide_quit_instance)",
    listTasks: "Task List is unsupported in v1 (plan answer 4)",
    addTask: "Task List is unsupported in v1 (plan answer 4)",
    clearTasks: "Task List is unsupported in v1 (plan answer 4)",
    listOutputPanes: "VS Code's API cannot enumerate output channels",
    listItemTemplates: "Visual Studio item templates have no VS Code equivalent",
    listProjects: "The solution project tree (ide_list_projects) is read from the Visual Studio solution; VS Code has no equivalent in v1",
    symbolKeys: "Documentation comment IDs come from Roslyn in the open Visual Studio solution; VS Code has no equivalent",
    testHotReloadState: "VS-only name; VS Code serves hotReloadState",
    packageUpdate: "Visual Studio's NuGet installer; for VS Code package_update_confirm runs dotnet add package",
    extensionInstall: "Visual Studio's extension manager; for VS Code extension_add_confirm runs code --install-extension",
    // Roslyn refactorings run on the C# engines, which VS Code cannot host (plan answer 1).
    checkDocs: "Roslyn refactoring; VS Code cannot host the C# engines (plan answer 1)",
    listCodeActions: "Roslyn refactoring; VS Code cannot host the C# engines (plan answer 1)",
    removeUnused: "Roslyn refactoring; VS Code cannot host the C# engines (plan answer 1)",
    updateDocs: "Roslyn refactoring; VS Code cannot host the C# engines (plan answer 1)",
    convert: "Roslyn refactoring; VS Code cannot host the C# engines (plan answer 1)",
    extractInterface: "Roslyn refactoring; VS Code cannot host the C# engines (plan answer 1)",
    extractValue: "Roslyn refactoring; VS Code cannot host the C# engines (plan answer 1)",
    inlineMethod: "Roslyn refactoring; VS Code cannot host the C# engines (plan answer 1)",
    extractMethod: "Roslyn refactoring; VS Code cannot host the C# engines (plan answer 1)",
    applyCodeAction: "Roslyn refactoring; VS Code cannot host the C# engines (plan answer 1)",
    extractPartial: "Roslyn refactoring; VS Code cannot host the C# engines (plan answer 1)",
    mergePartial: "Roslyn refactoring; VS Code cannot host the C# engines (plan answer 1)",
    organizeFile: "Roslyn refactoring; VS Code cannot host the C# engines (plan answer 1)",
    moveMember: "Roslyn refactoring; VS Code cannot host the C# engines (plan answer 1)",
    generateMembers: "Roslyn refactoring; VS Code cannot host the C# engines (plan answer 1)",    completeAt: "Completion comes from Visual Studio's in-IDE Roslyn workspace; VS Code's own IntelliSense serves the editor (no VS Code handler yet)",

};

describe("VS Code parity with the Visual Studio bridge", () => {
    it("every VS action is handled, planned, or listed as unsupported", () => {
        const missing = vsActions.filter((name) => !vsCodeActions.has(name) && !(name in planned) && !(name in unsupported));
        expect(missing, `actions with no VS Code handler, plan unit or reason: ${missing.join(", ")}`).toEqual([]);
    });

    it("planned and unsupported names are real VS actions", () => {
        const known = new Set(vsActions);
        const stale = [...Object.keys(planned), ...Object.keys(unsupported)].filter((name) => !known.has(name));
        expect(stale, `names not in IdeActions.cs: ${stale.join(", ")}`).toEqual([]);
    });

    it("a planned name is not already handled", () => {
        const done = Object.keys(planned).filter((name) => vsCodeActions.has(name));
        expect(done, `remove these from planned: ${done.join(", ")}`).toEqual([]);
    });
});
