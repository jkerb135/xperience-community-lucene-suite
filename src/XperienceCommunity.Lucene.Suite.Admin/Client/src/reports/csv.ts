type CsvCell = string | number | null;

/** One cell; text with a comma, a quote (\u0022) or a line break is quoted, and its own quotes are doubled. */
const csvCell = (cell: CsvCell): string =>
  typeof cell === "string" && /[\u0022,\r\n]/.test(cell) ? `\u0022${cell.replace(/\u0022/g, "\u0022\u0022")}\u0022` : String(cell ?? "");

/**
 * The rows as CSV text (RFC 4180): numbers as plain numbers with a decimal point, null as an empty cell.
 * @param rows The header row and the data rows.
 */
export const toCsv = (rows: readonly (readonly CsvCell[])[]): string =>
  rows.map((row) => row.map(csvCell).join(",")).join("\r\n");

/**
 * Downloads the rows as a CSV file. The file starts with a byte order mark, without which Excel misreads characters such as "≤".
 * @param fileName The name of the file, with its extension.
 * @param rows The header row and the data rows.
 */
export const downloadCsv = (fileName: string, rows: readonly (readonly CsvCell[])[]) => {
  const url = URL.createObjectURL(new Blob([`\uFEFF${toCsv(rows)}`], { type: "text/csv;charset=utf-8" }));
  const link = document.createElement("a");
  link.href = url;
  link.download = fileName;
  link.click();
  URL.revokeObjectURL(url);
};
