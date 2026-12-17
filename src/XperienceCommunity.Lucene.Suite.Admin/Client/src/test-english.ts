import { readFileSync } from "node:fs";
import i18next from "i18next";

/** The XML entities a resx value can hold, and their characters. */
const ENTITIES: Readonly<Record<string, string>> = { amp: "&", lt: "<", gt: ">", quot: '"', apos: "'" };

/**
 * Every key and English string of the Suite's client resource file, as the admin serves them.
 * @returns The strings by key, XML entities decoded.
 */
export const englishStrings = (): Record<string, string> => {
  const resx = readFileSync(new URL("../../Resources/LuceneSuiteAdminClientResources.resx", import.meta.url), "utf8");
  return Object.fromEntries(
    [...resx.matchAll(/<data name="([^"]+)"[^>]*>\s*<value>([\s\S]*?)<\/value>/g)].map(([, key, value]) => [
      key,
      value.replace(/&(amp|lt|gt|quot|apos);/g, (_, entity: string) => ENTITIES[entity]),
    ]),
  );
};

// Node tests import this module first: it loads the English strings into i18next with i18next's own defaults. The admin
// keeps the default key and namespace separators too; HTML escaping stays on here, so a text that does not turn it off shows.
await i18next.init({ lng: "en", fallbackLng: "en", resources: { en: { translation: englishStrings() } } });
