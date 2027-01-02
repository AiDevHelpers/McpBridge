import { existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import * as path from "node:path";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";
import { applyEdits, detectBom, replaceInFile } from "./fileEdit.js";

function freshRoot(): string {
    const root = mkdtempSync(path.join(tmpdir(), "fileedit-"));
    mkdirSync(path.join(root, ".git"));
    return root;
}

// The shared cases live in the IdeHelpers submodule. Walk up from this file until the data file is found; fail when it is not.
function sharedCasesPath(): string {
    for (let dir = path.dirname(fileURLToPath(import.meta.url)); ; dir = path.dirname(dir)) {
        for (const candidate of [
            path.join(dir, "external", "IdeHelpers", "conformance", "newline-cases.json"),
            path.join(dir, "conformance", "newline-cases.json"),
        ]) {
            if (existsSync(candidate)) {
                return candidate;
            }
        }
        if (path.dirname(dir) === dir) {
            throw new Error("newline-cases.json was not found; the shared cases are required.");
        }
    }
}

interface SharedCase {
    name: string;
    inputHex: string;
    edits: Array<{ oldText: string; newText: string; occurrence?: number }>;
    expect: { hex?: string; matches?: number; refused?: boolean };
}

function sharedCases(): SharedCase[] {
    const data = JSON.parse(readFileSync(sharedCasesPath(), "utf8")) as { cases: SharedCase[] };
    if (!Array.isArray(data.cases) || data.cases.length === 0) {
        throw new Error("newline-cases.json has no cases.");
    }
    return data.cases;
}

describe("detectBom", () => {
    it("reads UTF-8, UTF-16 LE and UTF-16 BE byte order marks", () => {
        expect(detectBom(Buffer.from([0xef, 0xbb, 0xbf, 0x61]))).toEqual({ encoding: "utf8", bomLength: 3 });
        expect(detectBom(Buffer.from([0xff, 0xfe, 0x61, 0x00]))).toEqual({ encoding: "utf16le", bomLength: 2 });
        expect(detectBom(Buffer.from([0xfe, 0xff, 0x00, 0x61]))).toEqual({ encoding: "utf16be", bomLength: 2 });
    });

    it("reads UTF-32 marks, in either order, so they can be refused by name", () => {
        expect(detectBom(Buffer.from([0xff, 0xfe, 0x00, 0x00, 0x61, 0x00, 0x00, 0x00]))).toEqual({ encoding: "utf32le", bomLength: 4 });
        expect(detectBom(Buffer.from([0x00, 0x00, 0xfe, 0xff, 0x00, 0x00, 0x00, 0x61]))).toEqual({ encoding: "utf32be", bomLength: 4 });
    });

    it("defaults to UTF-8 with no BOM", () => {
        expect(detectBom(Buffer.from("abc", "utf8"))).toEqual({ encoding: "utf8", bomLength: 0 });
    });
});

describe("applyEdits", () => {
    it("replaces every match when occurrence is 0", () => {
        const r = applyEdits("a b a", [{ oldText: "a", newText: "x" }]);
        expect(r.text).toBe("x b x");
        expect(r.matches).toBe(2);
    });

    it("replaces only the Nth match when occurrence is N", () => {
        const r = applyEdits("a b a", [{ oldText: "a", newText: "x", occurrence: 2 }]);
        expect(r.text).toBe("a b x");
    });

    it("refuses an oldText with no match", () => {
        expect(() => applyEdits("abc", [{ oldText: "zzz", newText: "x" }])).toThrow(/no match/i);
    });

    it("stops at the first failing edit in a batch", () => {
        expect(() => applyEdits("abc", [
            { oldText: "a", newText: "x" },
            { oldText: "zzz", newText: "y" },
        ])).toThrow(/no match/i);
    });

    it("counts overlapping candidates without overlap: aaaa with aa gives index 0 and 2, and occurrence 3 is missing", () => {
        expect(applyEdits("aaaa", [{ oldText: "aa", newText: "X", occurrence: 2 }]).text).toBe("aaX");
        expect(() => applyEdits("aaaa", [{ oldText: "aa", newText: "X", occurrence: 3 }])).toThrow(/occurrence 3/);
    });

    it("takes the file's own ending for the written text, and keeps untouched lines byte-identical", () => {
        expect(applyEdits("a\r\nb\nc", [{ oldText: "a", newText: "x\ny" }]).text).toBe("x\r\ny\r\nb\nc");
    });

    it("inserts after a mixed anchor and keeps the anchor's bytes", () => {
        expect(applyEdits("a\r\nb\nc\r\n", [{ oldText: "a\nb\nc", newText: "x\ny", insert: "after" }]).text).toBe("a\r\nb\ncx\r\ny\r\n");
    });

    it("inserts before an anchor and takes the anchor region's ending", () => {
        expect(applyEdits("a\r\nb\r\n", [{ oldText: "b", newText: "x\ny", insert: "before" }]).text).toBe("a\r\nx\r\nyb\r\n");
    });

    it("refuses an insert position that is neither before nor after", () => {
        expect(() => applyEdits("abc", [{ oldText: "b", newText: "x", insert: "middle" as "before" }])).toThrow(/before. or .after/);
    });
});

describe("shared newline cases", () => {
    const cases = sharedCases();

    it("loads a non-empty case list", () => {
        expect(cases.length).toBeGreaterThan(0);
    });

    for (const c of cases) {
        it(`${c.name}`, () => {
            const root = freshRoot();
            const file = path.join(root, "case.txt");
            const input = Buffer.from(c.inputHex, "hex");
            writeFileSync(file, input);

            if (c.expect.refused === true) {
                expect(() => replaceInFile(root, "case.txt", c.edits, true)).toThrow();
                expect(readFileSync(file).equals(input)).toBe(true);
                return;
            }

            const planned = replaceInFile(root, "case.txt", c.edits, false);
            expect(planned).toEqual({ planned: true, file: "case.txt", matches: c.expect.matches, wouldWrite: true });
            expect(readFileSync(file).equals(input)).toBe(true);

            replaceInFile(root, "case.txt", c.edits, true);
            expect(readFileSync(file).toString("hex")).toBe(c.expect.hex);
        });
    }
});

describe("replaceInFile", () => {
    it("plans without writing when confirm is not true", () => {
        const root = freshRoot();
        const file = path.join(root, "a.txt");
        writeFileSync(file, "one two");

        const r = replaceInFile(root, "a.txt", [{ oldText: "two", newText: "three" }], false);

        expect(r).toEqual({ planned: true, file: "a.txt", matches: 1, wouldWrite: true });
        expect(readFileSync(file, "utf8")).toBe("one two");
    });

    it("applies, keeps the BOM and writes a byte-exact backup", () => {
        const root = freshRoot();
        const file = path.join(root, "b.txt");
        const original = Buffer.concat([Buffer.from([0xff, 0xfe]), Buffer.from("hi there", "utf16le")]);
        writeFileSync(file, original);

        const r = replaceInFile(root, "b.txt", [{ oldText: "there", newText: "you" }], true);

        expect(r.planned).toBe(false);
        expect(r.linesChanged).toBe(1);
        const after = readFileSync(file);
        expect(after.subarray(0, 2)).toEqual(Buffer.from([0xff, 0xfe]));
        expect(after.subarray(2).toString("utf16le")).toBe("hi you");

        const backupDir = path.join(root, ".aidevhelpers", "backups");
        const backups = readdirSync(backupDir);
        expect(backups).toHaveLength(1);
        expect(readFileSync(path.join(backupDir, backups[0]!))).toEqual(original);
        expect(r.backupPath).toBe(path.join(backupDir, backups[0]!));
    });

    it("keeps a UTF-16 BE file big-endian after an edit, and reports the exact changed line count", () => {
        const root = freshRoot();
        const file = path.join(root, "c.txt");
        writeFileSync(file, Buffer.concat([Buffer.from([0xfe, 0xff]), Buffer.from("hi there\nline two", "utf16le").swap16()]));

        const r = replaceInFile(root, "c.txt", [{ oldText: "there", newText: "you" }], true);

        expect(r.planned === false && r.linesChanged).toBe(1);
        const after = readFileSync(file);
        expect(after.subarray(0, 2)).toEqual(Buffer.from([0xfe, 0xff]));
        expect(Buffer.from(after.subarray(2)).swap16().toString("utf16le")).toBe("hi you\nline two");
    });

    it("refuses a lone carriage return and leaves the file byte-identical", () => {
        const root = freshRoot();
        const file = path.join(root, "cr.txt");
        const bytes = Buffer.from("a\rb", "utf8");
        writeFileSync(file, bytes);
        expect(() => replaceInFile(root, "cr.txt", [{ oldText: "a", newText: "z" }], true)).toThrow(/carriage return/i);
        expect(readFileSync(file).equals(bytes)).toBe(true);
    });

    it("refuses UTF-32 by name", () => {
        const root = freshRoot();
        const file = path.join(root, "u32.txt");
        writeFileSync(file, Buffer.from("fffe00006100000062000000", "hex"));
        expect(() => replaceInFile(root, "u32.txt", [{ oldText: "a", newText: "b" }], true)).toThrow(/UTF-32/);
    });

    it("refuses a file outside the repo root", () => {
        const root = freshRoot();
        expect(() => replaceInFile(root, path.join("..", "escape.txt"), [{ oldText: "a", newText: "b" }], true)).toThrow(/outside/i);
    });

    it("refuses a missing file", () => {
        const root = freshRoot();
        expect(() => replaceInFile(root, "missing.txt", [{ oldText: "a", newText: "b" }], true)).toThrow(/not found|no such/i);
    });
});
