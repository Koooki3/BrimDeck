"use strict";

const crypto = require("node:crypto");
const net = require("node:net");
const path = require("node:path");
const { execFileSync } = require("node:child_process");

const MAX_FRAME = 64 * 1024;
const PROTOCOL_VERSION = 1;

/**
 * Matches BrimDeck.Protocol.NoticeProtocol.PipeName(sessionId, userSid).
 * @param {number} sessionId
 * @param {string} userSid
 * @returns {string}
 */
function computePipeName(sessionId, userSid) {
  const hash = crypto
    .createHash("sha256")
    .update(String(userSid || ""), "utf8")
    .digest("hex")
    .slice(0, 16);
  return `BrimDeck.Notices.${sessionId}.${hash}`;
}

/**
 * Encodes a NoticeMessage into BrimDeck's 4-byte little-endian length-prefixed UTF-8 JSON frame.
 * @param {object} message
 * @returns {Buffer}
 */
function encodeFrame(message) {
  const payload = Buffer.from(JSON.stringify({ version: PROTOCOL_VERSION, ...message }), "utf8");
  if (payload.length > MAX_FRAME) {
    throw new RangeError(`Notice frame exceeds ${MAX_FRAME} bytes (${payload.length})`);
  }
  const frame = Buffer.allocUnsafe(4 + payload.length);
  frame.writeInt32LE(payload.length, 0);
  payload.copy(frame, 4);
  return frame;
}

/**
 * Decodes one complete frame from buffer if available.
 * @param {Buffer} buffer
 * @returns {{ message: object, rest: Buffer } | null}
 */
function tryDecodeFrame(buffer) {
  if (buffer.length < 4) return null;
  const length = buffer.readInt32LE(0);
  if (length < 0 || length > MAX_FRAME) {
    throw new RangeError(`Invalid frame length: ${length}`);
  }
  if (buffer.length < 4 + length) return null;
  const json = buffer.subarray(4, 4 + length).toString("utf8");
  const message = JSON.parse(json);
  return { message, rest: buffer.subarray(4 + length) };
}

/**
 * Resolves the local IPC endpoint path:
 * - Windows: \\.\pipe\BrimDeck.Notices.<sessionId>.<sha256(sid)[..16]>
 * - Linux/WSL: $XDG_RUNTIME_DIR/brimdeck-notify.sock
 * @param {{ pipeOverride?: string }} [options]
 * @returns {string | null}
 */
function resolveEndpoint(options = {}) {
  if (options.pipeOverride) return options.pipeOverride;
  if (process.platform === "win32") {
    try {
      const out = execFileSync(
        "powershell.exe",
        [
          "-NoProfile",
          "-NonInteractive",
          "-Command",
          "$p=[Diagnostics.Process]::GetCurrentProcess().SessionId;$s=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value;Write-Output \"$p|$s\""
        ],
        { encoding: "utf8", timeout: 2500, windowsHide: true }
      ).trim();
      const [sidStr, userSid] = out.split("|");
      const sessionId = Number.parseInt(sidStr, 10);
      if (Number.isFinite(sessionId) && userSid) {
        return `\\\\.\\pipe\\${computePipeName(sessionId, userSid)}`;
      }
    } catch {
      return null;
    }
    return null;
  }
  const runtimeDir = process.env.XDG_RUNTIME_DIR;
  if (runtimeDir) return path.join(runtimeDir, "brimdeck-notify.sock");
  return null;
}

/**
 * Sends one NoticeMessage over local Named Pipe or Unix Socket and waits for one reply frame.
 * @param {string} endpoint
 * @param {object} message
 * @param {number} [timeoutMs]
 * @returns {Promise<object>}
 */
function sendFrame(endpoint, message, timeoutMs = 2000) {
  return new Promise((resolve, reject) => {
    const frame = encodeFrame(message);
    const socket = net.createConnection(endpoint);
    let settled = false;
    let incoming = Buffer.alloc(0);

    const finish = (err, reply) => {
      if (settled) return;
      settled = true;
      clearTimeout(timer);
      socket.destroy();
      if (err) reject(err);
      else resolve(reply);
    };

    const timer = setTimeout(() => finish(new Error("timeout")), timeoutMs);

    socket.on("connect", () => {
      socket.write(frame);
    });
    socket.on("data", (chunk) => {
      incoming = Buffer.concat([incoming, chunk]);
      try {
        const decoded = tryDecodeFrame(incoming);
        if (decoded) finish(null, decoded.message);
      } catch (err) {
        finish(err);
      }
    });
    socket.on("error", (err) => finish(err));
    socket.on("close", () => {
      if (!settled) finish(new Error("closed-before-reply"));
    });
  });
}

module.exports = {
  MAX_FRAME,
  PROTOCOL_VERSION,
  computePipeName,
  encodeFrame,
  tryDecodeFrame,
  resolveEndpoint,
  sendFrame
};
