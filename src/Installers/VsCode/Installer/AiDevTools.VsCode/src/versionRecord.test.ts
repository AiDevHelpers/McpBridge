import { describe, expect, test } from "vitest";
import * as fs from "node:fs";
import * as os from "node:os";
import * as path from "node:path";
import { recordFor, writeVersionRecord } from "./versionRecord.js";

describe("VS Code version record", () => {
    test("stable VS Code writes its own record", () => {
        expect(recordFor("Visual Studio Code")).toEqual({ component: "VsCode", file: "vscode.json" });
    });

    test("Insiders writes a separate record, so the two installs do not overwrite each other", () => {
        expect(recordFor("Visual Studio Code - Insiders")).toEqual({ component: "VsCodeInsiders", file: "vscode-insiders.json" });
    });

    test("the record holds the component, version and time", () => {
        const folder = fs.mkdtempSync(path.join(os.tmpdir(), "adh-vscode-record-"));
        try {
            writeVersionRecord(folder, recordFor("Visual Studio Code - Insiders"), "0.1.0", new Date("2026-12-03T10:00:00Z"));

            const written = JSON.parse(fs.readFileSync(path.join(folder, "vscode-insiders.json"), "utf8"));
            expect(written).toEqual({ Component: "VsCodeInsiders", Version: "0.1.0", ReportedUtc: "2026-12-03T10:00:00.000Z" });
        } finally {
            fs.rmSync(folder, { recursive: true, force: true });
        }
    });
});
