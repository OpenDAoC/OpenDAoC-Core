import { fireEvent, render, screen } from "@testing-library/react";
import { vi, describe, it, expect } from "vitest";
import Article from "./Article";
import { safeUrl, wikiLinkTarget, type WikiArticle } from "./api";

vi.mock("../../runtime", () => ({ openExternal: vi.fn() }));

const article: WikiArticle = {
  id: "root",
  title: "Alchemy",
  links: [{ id: "abc123", slug: "buff-potions", title: "Buff Potions" }],
  blocks: {
    root: { type: "page", content: ["text", "table", "link", "toggle", "bad"] },
    text: {
      type: "text",
      properties: { title: [["Prepare your herbs", [["b"]]]] },
    },
    table: {
      type: "table",
      content: ["row"],
      format: { table_block_column_order: ["a", "b"] },
    },
    row: {
      type: "table_row",
      properties: { a: [["Duration"]], b: [["20 minutes"]] },
    },
    link: {
      type: "text",
      properties: { title: [["Read potions", [["a", "/wiki/buff-potions"]]]] },
    },
    toggle: {
      type: "toggle",
      properties: { title: [["Details"]] },
      content: ["text"],
    },
    bad: {
      type: "text",
      properties: { title: [["Unsafe link", [["a", "javascript:alert(1)"]]]] },
    },
  },
};

describe("wiki article", () => {
  it("renders rich text and table cells, and navigates wiki links inside BTUI", () => {
    const onNavigate = vi.fn();
    const { container } = render(
      <Article article={article} onNavigate={onNavigate} />,
    );
    expect(container.querySelector("strong")).toHaveTextContent(
      "Prepare your herbs",
    );
    expect(
      screen.getByRole("cell", { name: "20 minutes" }),
    ).toBeInTheDocument();
    fireEvent.click(screen.getByRole("link", { name: "Read potions" }));
    expect(onNavigate).toHaveBeenCalledWith("abc123");
    expect(
      screen.queryByRole("link", { name: "Unsafe link" }),
    ).not.toBeInTheDocument();
    expect(container.querySelector("details")).toHaveTextContent("Details");
  });

  it("accepts safe images/links and rejects executable URLs and lookalike wiki domains", () => {
    expect(safeUrl("javascript:alert(1)")).toBeUndefined();
    expect(safeUrl("data:text/html,test")).toBeUndefined();
    expect(safeUrl("https://example.com/image.png")).toBe(
      "https://example.com/image.png",
    );
    expect(
      wikiLinkTarget("https://other.com/wiki/buff-potions", article.links),
    ).toBeUndefined();
    expect(
      wikiLinkTarget(
        "https://blackthorn-daoc.com/wiki/buff-potions",
        article.links,
      ),
    ).toBe("abc123");
  });
});
