"use client";

import { useSyncExternalStore } from "react";

const KEY = "shopping-ui.user";
/** The seeded order in Ordering.API belongs to this user, so the demo has data from the first start. */
export const DEFAULT_USER = "swn";
const listeners = new Set<() => void>();

function subscribe(listener: () => void) {
  listeners.add(listener);
  window.addEventListener("storage", listener);
  return () => {
    listeners.delete(listener);
    window.removeEventListener("storage", listener);
  };
}

export function setUserName(value: string) {
  window.localStorage.setItem(KEY, value.trim() || DEFAULT_USER);
  listeners.forEach((l) => l());
}

/** The "logged in" shopper. There is no authentication in the backend, the user name is just a key. */
export function useUserName(): string {
  return useSyncExternalStore(
    subscribe,
    () => window.localStorage.getItem(KEY) ?? DEFAULT_USER,
    () => DEFAULT_USER,
  );
}
