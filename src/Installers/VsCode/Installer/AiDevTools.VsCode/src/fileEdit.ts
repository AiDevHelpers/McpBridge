import * as crypto from "crypto";
import * as fs from "fs";
import * as path from "path";

// The single-file edit engine behind the replaceInFile bridge action. It follows FileEditHelper's rules: a byte-exact backup
// before every write, the BOM kept, an atomic write, and a batch that stops at the first failing edit. No VS Code API here,
// so it is testable on its own.
//
// Newlines: matching runs over text where each CRLF is one line break, so an LF in an edit matches a CRLF in the file. The
// written text takes the ending of the region it replaces (see endingFor). A lone CR is refused, and so is anything that is
// not valid text in its encoding; the file is then left byte-identical.

export type Encoding = "utf8" | "utf16le" | "utf16be" | "utf32le" | "utf32be";

export interface BomInfo {
    encoding: Encoding;
    bomLength: number;
}

export interface Edit {
    oldText: string;
    newText: string;
    occurrence?: number;
    // "before" or "after" makes the edit an insert: newText is added at the start or end of the matched anchor (oldText), and the
    // anchor's own bytes are never rewritten. An insert uses occurrence N, or the first match.
    insert?: "before" | "after";
}

export interface ApplyResult {
    text: string;
    matches: number;
}

export type ReplaceResult =
    | { planned: true; file: string; matches: number; wouldWrite: true }
    | { planned: false; file: string; linesChanged: number; backupPath: string };

interface Span {
    start: number;
    length: number;
}

// Reads the byte order mark. No BOM means UTF-8. UTF-32 marks are read so they can be refused by name.
export function detectBom(bytes: Buffer): BomInfo {
    if (bytes.length >= 4 && bytes[0] === 0xff && bytes[1] === 0xfe && bytes[2] === 0 && bytes[3] === 0) {
        return { encoding: "utf32le", bomLength: 4 };
    }
    if (bytes.length >= 4 && bytes[0] === 0 && bytes[1] === 0 && bytes[2] === 0xfe && bytes[3] === 0xff) {
        return { encoding: "utf32be", bomLength: 4 };
    }
    if (bytes.length >= 3 && bytes[0] === 0xef && bytes[1] === 0xbb && bytes[2] === 0xbf) {
        return { encoding: "utf8", bomLength: 3 };
    }
    if (bytes.length >= 2 && bytes[0] === 0xff && bytes[1] === 0xfe) {
        return { encoding: "utf16le", bomLength: 2 };
    }
    if (bytes.length >= 2 && bytes[0] === 0xfe && bytes[1] === 0xff) {
        return { encoding: "utf16be", bomLength: 2 };
    }
    return { encoding: "utf8", bomLength: 0 };
}

// Strict decode of a file body (BOM already removed). Refuses UTF-32, invalid bytes, a NUL, and a lone CR. Throws with the reason.
export function decodeText(body: Buffer, encoding: Encoding): string {
    if (encoding === "utf32le" || encoding === "utf32be") {
        throw new Error("UTF-32 files are not supported; refusing to edit.");
    }
    let text: string;
    try {
        if (encoding === "utf8") {
            text = new TextDecoder("utf-8", { fatal: true, ignoreBOM: true }).decode(body);
        } else {
            if (body.length % 2 !== 0) {
                throw new Error("odd byte count");
            }
            const le = encoding === "utf16be" ? swapPairs(body) : body;
            text = new TextDecoder("utf-16le", { fatal: true, ignoreBOM: true }).decode(le);
        }
    } catch {
        throw new Error("The file is not valid text in its encoding; refusing to edit it.");
    }
    if (text.includes("\0")) {
        throw new Error("The file contains a NUL byte; refusing to edit a binary file.");
    }
    if (/\r(?!\n)/.test(text)) {
        throw new Error("The file has a carriage return that is not part of a CRLF; refusing to edit it.");
    }
    return text;
}

// Encodes text back to the file's encoding, without a BOM.
export function encodeText(text: string, encoding: Encoding): Buffer {
    if (encoding === "utf8") {
        return Buffer.from(text, "utf8");
    }
    if (encoding === "utf16le") {
        return Buffer.from(text, "utf16le");
    }
    return swapPairs(Buffer.from(text, "utf16le"));
}

// Big-endian UTF-16 is read and written by swapping each byte pair, so one string logic serves both.
function swapPairs(bytes: Buffer): Buffer {
    const out = Buffer.from(bytes);
    for (let i = 0; i + 1 < out.length; i += 2) {
        const hi = out[i]!;
        out[i] = out[i + 1]!;
        out[i + 1] = hi;
    }
    return out;
}

// Gives each CRLF one character (LF), and keeps, for every character of that text, its index in the original.
function normalize(original: string): { text: string; map: number[] } {
    let text = "";
    const map: number[] = [];
    for (let i = 0; i < original.length; i++) {
        if (original[i] === "\r" && original[i + 1] === "\n") {
            text += "\n";
            map.push(i);
            i++;
            continue;
        }
        text += original[i];
        map.push(i);
    }
    map.push(original.length);
    return { text, map };
}

// An edit's CRLF is one LF, so it matches the same way a file's CRLF does.
function foldEditText(value: string): string {
    return value.replace(/\r\n/g, "\n");
}

// Every non-overlapping match, left to right, as spans of the original text. An edit that starts with an LF does not match the LF
// of a CRLF pair: such a match would begin inside the pair.
function findAll(original: string, oldText: string): Span[] {
    const folded = foldEditText(oldText);
    if (folded.length === 0) {
        return [];
    }
    const norm = normalize(original);
    const spans: Span[] = [];
    let idx = norm.text.indexOf(folded, 0);
    while (idx >= 0) {
        const start = norm.map[idx]!;
        const insidePair = oldText.startsWith("\n") && original[start] === "\r";
        if (!insidePair) {
            const end = norm.map[idx + folded.length]!;
            spans.push({ start, length: end - start });
        }
        idx = norm.text.indexOf(folded, idx + folded.length);
    }
    return spans;
}

function countCrlf(text: string): number {
    let count = 0;
    for (let i = 0; i + 1 < text.length; i++) {
        if (text[i] === "\r" && text[i + 1] === "\n") {
            count++;
        }
    }
    return count;
}

function countLf(text: string): number {
    let count = 0;
    for (const c of text) {
        if (c === "\n") {
            count++;
        }
    }
    return count;
}

// The file's own ending by majority: CRLF on a tie, LF when it has no line breaks.
function majorityEnding(original: string): string {
    const crlf = countCrlf(original);
    const lf = countLf(original) - crlf;
    if (crlf === 0 && lf === 0) {
        return "\n";
    }
    return crlf >= lf ? "\r\n" : "\n";
}

// The ending the written text takes for a matched region. A one-line region takes its line's terminator; a region on a last line
// with no terminator takes the file's majority. A multi-line region takes its own ending when uniform, else the file's majority.
function endingFor(original: string, span: Span, majority: string): string {
    const region = original.slice(span.start, span.start + span.length);
    if (!region.includes("\n")) {
        const next = original.indexOf("\n", span.start + span.length);
        if (next < 0) {
            return majority;
        }
        return next > 0 && original[next - 1] === "\r" ? "\r\n" : "\n";
    }
    const crlf = countCrlf(region);
    const lf = countLf(region) - crlf;
    if (crlf > 0 && lf === 0) {
        return "\r\n";
    }
    if (lf > 0 && crlf === 0) {
        return "\n";
    }
    return majority;
}

function splice(text: string, spans: Span[], replacement: (span: Span) => string): string {
    let out = "";
    let pos = 0;
    for (const span of spans) {
        out += text.slice(pos, span.start) + replacement(span);
        pos = span.start + span.length;
    }
    return out + text.slice(pos);
}

// Applies the edits in order to text. Each edit needs at least one match; the batch stops at the first edit that has none.
// occurrence 0 (the default) replaces every match, N replaces only the Nth. The line ending of the majority is taken from the
// text the batch started with, not from the text after earlier edits.
export function applyEdits(text: string, edits: Edit[]): ApplyResult {
    const majority = majorityEnding(text);
    let current = text;
    let total = 0;
    for (const edit of edits) {
        if (edit.oldText.length === 0) {
            throw new Error("An edit needs a non-empty oldText.");
        }
        const found = findAll(current, edit.oldText);
        if (found.length === 0) {
            throw new Error(`No match for oldText '${edit.oldText}'.`);
        }
        total += found.length;
        const before = current;
        if (edit.insert !== undefined) {
            if (edit.insert !== "before" && edit.insert !== "after") {
                throw new Error(`insert must be "before" or "after", not '${String(edit.insert)}'.`);
            }
            const anchorNumber = edit.occurrence && edit.occurrence > 0 ? edit.occurrence : 1;
            const anchor = found[anchorNumber - 1];
            if (anchor === undefined) {
                throw new Error(`The file has ${found.length} match(es); occurrence ${anchorNumber} does not exist.`);
            }
            const content = foldEditText(edit.newText).replace(/\n/g, endingFor(before, anchor, majority));
            const at = edit.insert === "before" ? anchor.start : anchor.start + anchor.length;
            current = before.slice(0, at) + content + before.slice(at);
            continue;
        }
        const occurrence = edit.occurrence ?? 0;
        const chosen = occurrence === 0 ? found : [found[occurrence - 1]].filter((s): s is Span => s !== undefined);
        if (chosen.length === 0) {
            throw new Error(`The file has ${found.length} match(es); occurrence ${occurrence} does not exist.`);
        }
        current = splice(before, chosen, (span) => foldEditText(edit.newText).replace(/\n/g, endingFor(before, span, majority)));
    }
    return { text: current, matches: total };
}

// True when target is root or inside it, comparing resolved paths.
function isInside(root: string, target: string): boolean {
    const rel = path.relative(root, target);
    return rel === "" || (!rel.startsWith("..") && !path.isAbsolute(rel));
}

// Any link (symlink or junction) on the way to the file, including the file itself, refuses the edit.
function refuseLinks(root: string, target: string): void {
    for (let current = target; isInside(root, current) && current !== root; current = path.dirname(current)) {
        if (fs.existsSync(current) && fs.lstatSync(current).isSymbolicLink()) {
            throw new Error(`'${path.relative(root, current)}' is a link or junction; refusing to edit through it.`);
        }
    }
}

function backupName(relative: string): string {
    const now = new Date();
    const pad = (n: number, w = 2) => String(n).padStart(w, "0");
    const stamp = `${now.getFullYear()}${pad(now.getMonth() + 1)}${pad(now.getDate())}_${pad(now.getHours())}${pad(now.getMinutes())}${pad(now.getSeconds())}_${pad(now.getMilliseconds(), 3)}`;
    const safe = relative.replace(/[\\/:*?"<>|]/g, "_");
    return `${stamp}_${crypto.randomBytes(3).toString("hex")}_${safe}`;
}

// Reads a whole file as text with the strict rules. Throws with the reason when the file is refused.
export function readText(bytes: Buffer): { bom: BomInfo; text: string } {
    const bom = detectBom(bytes);
    return { bom, text: decodeText(bytes.subarray(bom.bomLength), bom.encoding) };
}

// Plans or applies one file's edits. A plan writes nothing. An apply writes a byte-exact backup first, then the new text atomically.
export function replaceInFile(root: string, file: string, edits: Edit[], confirm: boolean): ReplaceResult {
    const resolvedRoot = path.resolve(root);
    const target = path.resolve(resolvedRoot, file);
    if (!isInside(resolvedRoot, target)) {
        throw new Error(`'${file}' is outside the repo root.`);
    }
    const relative = path.relative(resolvedRoot, target);
    refuseLinks(resolvedRoot, target);
    if (!fs.existsSync(target)) {
        throw new Error(`File not found: '${relative}'.`);
    }

    const original = fs.readFileSync(target);
    const { bom, text: decoded } = readText(original);
    const result = applyEdits(decoded, edits);

    if (!confirm) {
        return { planned: true, file: relative, matches: result.matches, wouldWrite: true };
    }

    const backupDir = path.join(resolvedRoot, ".aidevhelpers", "backups");
    fs.mkdirSync(backupDir, { recursive: true });
    const backupPath = path.join(backupDir, backupName(relative));
    fs.writeFileSync(backupPath, original);

    const bomBytes = bom.bomLength === 0 ? Buffer.alloc(0) : original.subarray(0, bom.bomLength);
    const temp = `${target}.${crypto.randomBytes(4).toString("hex")}.tmp`;
    fs.writeFileSync(temp, Buffer.concat([bomBytes, encodeText(result.text, bom.encoding)]));
    fs.renameSync(temp, target);

    return { planned: false, file: relative, linesChanged: countChangedLines(decoded, result.text), backupPath };
}

function countChangedLines(before: string, after: string): number {
    const a = before.split("\n");
    const b = after.split("\n");
    let changed = Math.abs(a.length - b.length);
    for (let i = 0; i < Math.min(a.length, b.length); i++) {
        if (a[i] !== b[i]) {
            changed++;
        }
    }
    return changed;
}
