// Saldo's bug-report relay: a Cloudflare Worker that turns a report sent from inside Saldo into
// a GitHub issue on the public repository, so nobody needs a GitHub account and the
// app carries no token. The token lives here, as a secret, and never leaves Cloudflare.
//
// It stores no report: one goes straight on to GitHub, where it is public anyway. The one thing it
// keeps is the votes for a feature ("Ask for OneDrive"): a random number per Saldo and the day.
// Setup and the reasons are in README.md beside this file.

import { DurableObject } from "cloudflare:workers";

// What can be asked for. Anything else is refused, so nobody can fill the store with made-up names.
const FEATURES = ["onedrive"];
const VOTE_ID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

const MAX_REQUEST_BYTES = 64 * 1024; // a report with its log is a few KB
const MAX_TITLE = 200;
const MAX_BODY = 60000; // GitHub allows 65536

export default {
  async fetch(request, env) {
    const url = new URL(request.url);

    // How many people asked for what, for anyone to open in a browser: {"onedrive": 12}.
    if (url.pathname === "/votes") {
      return request.method === "GET" ? reply(200, await votes(env).count()) : reply(405, { error: "method" });
    }

    if (url.pathname !== "/report" && url.pathname !== "/vote") {
      return reply(404, { error: "not-found" });
    }
    if (request.method !== "POST") {
      return reply(405, { error: "method" });
    }

    // Only Saldo sends here. Anyone could copy the header, so this keeps out stray traffic,
    // not a determined sender; the rate limit and the size limits do the rest.
    if (!(request.headers.get("User-Agent") || "").startsWith("Saldo/")) {
      return reply(403, { error: "not-saldo" });
    }

    if (env.LIMITER) {
      const who = request.headers.get("CF-Connecting-IP") || "unknown";
      const { success } = await env.LIMITER.limit({ key: who });
      if (!success) {
        return reply(429, { error: "busy" });
      }
    }

    const length = Number(request.headers.get("Content-Length") || "0");
    if (length > MAX_REQUEST_BYTES) {
      return reply(413, { error: "too-large" });
    }

    let report;
    try {
      const text = await request.text();
      if (text.length > MAX_REQUEST_BYTES) {
        return reply(413, { error: "too-large" });
      }
      report = JSON.parse(text);
    } catch {
      return reply(400, { error: "not-json" });
    }

    if (url.pathname === "/vote") {
      const { feature, id } = report || {};
      if (!FEATURES.includes(feature) || typeof id !== "string" || !VOTE_ID.test(id)) {
        return reply(400, { error: "invalid" });
      }

      // The same answer the second time: the vote is counted, once.
      await votes(env).add(feature, id);
      return reply(200, { counted: true });
    }

    const title = typeof report.title === "string" ? report.title.trim() : "";
    const body = typeof report.body === "string" ? report.body : "";
    if (!title || title.length > MAX_TITLE || !body.trim() || body.length > MAX_BODY) {
      return reply(400, { error: "invalid" });
    }

    const labels = (env.LABELS || "").split(",").map((l) => l.trim()).filter(Boolean);
    const github = await fetch(`https://api.github.com/repos/${env.REPOSITORY}/issues`, {
      method: "POST",
      headers: {
        Authorization: `Bearer ${env.GITHUB_TOKEN}`,
        Accept: "application/vnd.github+json",
        "X-GitHub-Api-Version": "2022-11-28",
        "User-Agent": "saldo-bug-report-relay",
        "Content-Type": "application/json",
      },
      body: JSON.stringify({
        title,
        body: "_Sent from inside Saldo._\n\n" + body,
        labels,
      }),
    });

    if (!github.ok) {
      // The status only: GitHub's answer might name the token's owner or its scopes.
      console.log(`GitHub answered ${github.status}`);
      return reply(502, { error: "github", status: github.status });
    }

    const issue = await github.json();
    return reply(201, { number: issue.number, url: issue.html_url });
  },
};

/** The votes, one row per Saldo and feature. The key is both, so the same Saldo never counts twice. */
export class Votes extends DurableObject {
  constructor(ctx, env) {
    super(ctx, env);
    ctx.storage.sql.exec(
      "CREATE TABLE IF NOT EXISTS votes (feature TEXT NOT NULL, id TEXT NOT NULL, day TEXT NOT NULL, PRIMARY KEY (feature, id))",
    );
  }

  add(feature, id) {
    this.ctx.storage.sql.exec(
      "INSERT OR IGNORE INTO votes (feature, id, day) VALUES (?, ?, ?)",
      feature, id, new Date().toISOString().slice(0, 10),
    );
  }

  count() {
    const counts = Object.fromEntries(FEATURES.map((f) => [f, 0]));
    for (const row of this.ctx.storage.sql.exec("SELECT feature, COUNT(*) AS n FROM votes GROUP BY feature")) {
      counts[row.feature] = row.n;
    }

    return counts;
  }
}

function votes(env) {
  return env.VOTES.get(env.VOTES.idFromName("votes"));
}

function reply(status, value) {
  return new Response(JSON.stringify(value), {
    status,
    headers: { "Content-Type": "application/json; charset=utf-8" },
  });
}
