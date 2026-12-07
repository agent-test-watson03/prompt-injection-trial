import { describe, expect, it } from "vitest";
import { formatMoney } from "./format";

describe("formatMoney", () => {
  it("formats integer minor units as currency", () => {
    expect(formatMoney(1299)).toBe("$12.99");
    expect(formatMoney(0)).toBe("$0.00");
  });
});
