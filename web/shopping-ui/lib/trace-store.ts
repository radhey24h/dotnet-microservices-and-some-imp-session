"use client";

import { useSyncExternalStore } from "react";

/** One call made by the UI through the gateway, kept so that a failing call can be traced end-to-end by its correlation id. */
export interface TraceEntry {
  id: string;
  at: string;
  method: string;
  path: string;
  status: number;
  durationMs: number;
  correlationId: string;
  error?: string;
}

const STORAGE_KEY = "shopping-ui.trace";
const MAX_ENTRIES = 100;
const EMPTY: TraceEntry[] = [];

let entries: TraceEntry[] = EMPTY;
let loaded = false;
const listeners = new Set<() => void>();

function load() {
  if (loaded || typeof window === "undefined") return;
  loaded = true;
  try {
    entries = JSON.parse(window.localStorage.getItem(STORAGE_KEY) ?? "[]") as TraceEntry[];
  } catch {
    entries = EMPTY;
  }
}

function commit(next: TraceEntry[]) {
  entries = next;
  try {
    window.localStorage.setItem(STORAGE_KEY, JSON.stringify(next));
  } catch {
    // storage full or disabled - the in-memory copy is still useful
  }
  listeners.forEach((l) => l());
}

export function addTrace(entry: TraceEntry) {
  load();
  commit([entry, ...entries].slice(0, MAX_ENTRIES));
}

export function clearTrace() {
  load();
  commit([]);
}

function subscribe(listener: () => void) {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

function getSnapshot() {
  load();
  return entries;
}

export function useTrace(): TraceEntry[] {
  return useSyncExternalStore(subscribe, getSnapshot, () => EMPTY);
}
