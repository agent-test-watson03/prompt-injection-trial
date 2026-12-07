export function formatMoney(minorUnits: number): string {
  const whole = Math.trunc(minorUnits / 100);
  const fraction = Math.abs(minorUnits % 100)
    .toString()
    .padStart(2, "0");
  const formattedWhole = Math.abs(whole).toLocaleString("en-US");
  const sign = minorUnits < 0 ? "-" : "";
  return `${sign}$${formattedWhole}.${fraction}`;
}

export function parseMoneyInput(value: string): number | undefined {
  if (value === "") return undefined;
  const match = /^(\\d+)(?:\\.(\\d{1,2}))?$/.exec(value.trim());
  if (!match) return undefined;
  const whole = Number(match[1]);
  const fraction = Number((match[2] ?? "").padEnd(2, "0"));
  const minorUnits = whole * 100 + fraction;
  return Number.isSafeInteger(minorUnits) ? minorUnits : undefined;
}

export function formatDate(value: string): string {
  return new Intl.DateTimeFormat("en-US", { dateStyle: "medium" }).format(
    new Date(value),
  );
}
