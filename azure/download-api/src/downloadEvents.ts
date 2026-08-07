// Download activity storage: one append blob per UTC day in the "downloads"
// container, each line a JSON record. Deliberately not Application Insights
// -- this is the one thing logged/queried with plain, inspectable blobs
// instead, on the Function's existing Managed Identity (already granted
// Storage Blob Data Owner on this account -- no extra RBAC needed).
import { BlobServiceClient } from "@azure/storage-blob";
import { DefaultAzureCredential } from "@azure/identity";

const STORAGE_ACCOUNT_URL = process.env.DOWNLOADS_STORAGE_ACCOUNT_URL ?? "";
const CONTAINER_NAME = "downloads";

const containerClient = new BlobServiceClient(
  STORAGE_ACCOUNT_URL,
  new DefaultAzureCredential(),
).getContainerClient(CONTAINER_NAME);

export interface DownloadEvent {
  timestamp: string;
  arch: string;
  country: string;
}

function blobNameForDay(day: string): string {
  return `${day}.jsonl`;
}

// Appends one {timestamp, arch, country} record as a JSON line to today's
// blob. Append blobs handle concurrent appendBlock calls safely -- no
// locking needed even with overlapping requests.
export async function logDownloadEvent(arch: string, country: string): Promise<void> {
  const timestamp = new Date().toISOString();
  const day = timestamp.slice(0, 10); // YYYY-MM-DD, UTC
  const line = Buffer.from(JSON.stringify({ timestamp, arch, country } satisfies DownloadEvent) + "\n");

  const appendBlobClient = containerClient.getAppendBlobClient(blobNameForDay(day));
  try {
    await appendBlobClient.appendBlock(line, line.length);
  } catch (err: unknown) {
    // Blob doesn't exist yet for a new day -- create it, then retry once.
    if ((err as { statusCode?: number }).statusCode === 404) {
      await appendBlobClient.createIfNotExists();
      await appendBlobClient.appendBlock(line, line.length);
    } else {
      throw err;
    }
  }
}

// Reads every event logged within the last `days` days (by blob name, so
// this is cheap -- no need to open blobs outside the window).
export async function listDownloadEvents(days: number): Promise<DownloadEvent[]> {
  const cutoff = new Date(Date.now() - days * 24 * 60 * 60 * 1000).toISOString().slice(0, 10);
  const events: DownloadEvent[] = [];

  for await (const blob of containerClient.listBlobsFlat()) {
    const day = blob.name.replace(/\.jsonl$/, "");
    if (day < cutoff) continue;

    const download = await containerClient.getBlobClient(blob.name).download();
    const text = await streamToString(download.readableStreamBody);
    for (const line of text.split("\n")) {
      if (!line.trim()) continue;
      try {
        events.push(JSON.parse(line) as DownloadEvent);
      } catch {
        // Skip a malformed line rather than fail the whole page.
      }
    }
  }

  events.sort((a, b) => b.timestamp.localeCompare(a.timestamp));
  return events;
}

async function streamToString(readable: NodeJS.ReadableStream | undefined): Promise<string> {
  if (!readable) return "";
  const chunks: Buffer[] = [];
  for await (const chunk of readable) {
    chunks.push(Buffer.isBuffer(chunk) ? chunk : Buffer.from(chunk));
  }
  return Buffer.concat(chunks).toString("utf-8");
}
