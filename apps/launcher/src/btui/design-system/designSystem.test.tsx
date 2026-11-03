import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import {
  BTButton,
  BTIconButton,
  BTProgressBar,
  BTSelect,
  BTTabs,
} from "./index";

describe("BTUI design system", () => {
  it("exposes button state and invokes user actions", async () => {
    const onClick = vi.fn();
    render(<BTButton onClick={onClick}>Craft</BTButton>);
    await userEvent.click(screen.getByRole("button", { name: "Craft" }));
    expect(onClick).toHaveBeenCalledOnce();
  });

  it("prevents disabled tab changes and selects enabled tabs", async () => {
    const onValueChange = vi.fn();
    render(
      <BTTabs
        value="one"
        onValueChange={onValueChange}
        tabs={[
          { value: "one", label: "One" },
          { value: "two", label: "Two" },
          { value: "locked", label: "Locked", disabled: true },
        ]}
      />,
    );

    expect(screen.getByRole("tab", { name: "One" })).toHaveAttribute(
      "aria-selected",
      "true",
    );
    await userEvent.click(screen.getByRole("tab", { name: "Two" }));
    await userEvent.click(screen.getByRole("tab", { name: "Locked" }));
    expect(onValueChange).toHaveBeenCalledExactlyOnceWith("two");

    // A disabled tab is marked with aria-disabled, not the `disabled`
    // attribute: Chromium fires no mouse events on a disabled control, so a
    // tab explaining why it is unavailable could never show its tooltip.
    const locked = screen.getByRole("tab", { name: "Locked" });
    expect(locked).toHaveAttribute("aria-disabled", "true");
    expect(locked).not.toBeDisabled();
  });

  it("routes a button title through the styled tooltip, not the OS one", () => {
    render(<BTButton title="Refresh the list">Refresh</BTButton>);
    // A native `title` renders an OS tooltip that ignores BTUI styling and, in
    // the in-game CEF host, shoves a screen-edge window inward.
    expect(screen.getByRole("button", { name: "Refresh" })).not.toHaveAttribute(
      "title",
    );
  });

  it("keeps the accessible name of an icon-only button carrying a tooltip", () => {
    render(
      <BTIconButton tooltip="Close">
        <span aria-hidden="true">x</span>
      </BTIconButton>,
    );
    expect(screen.getByRole("button", { name: "Close" })).toBeInTheDocument();
  });

  it("picks a drop-down option without a native select", async () => {
    const onChange = vi.fn();
    const { container } = render(
      <BTSelect
        ariaLabel="Stat"
        value={1}
        options={[
          { value: 1, label: "Strength" },
          { value: 2, label: "Dexterity" },
          { value: 3, label: "Acuity", disabled: true },
        ]}
        onChange={onChange}
      />,
    );

    // In game the page is painted offscreen by CEF and the platform's own
    // option popup has no surface to appear on — it takes the clicks while
    // staying invisible. The list has to be ordinary markup.
    expect(container.querySelector("select")).toBeNull();

    const trigger = screen.getByRole("button", { name: /Stat/ });
    expect(trigger).toHaveTextContent("Strength");

    await userEvent.click(trigger);
    await userEvent.click(screen.getByRole("menuitem", { name: "Dexterity" }));
    expect(onChange).toHaveBeenCalledExactlyOnceWith(2);
  });

  it("leaves the drop-down trigger in the layout slot its call site sized", () => {
    const { container } = render(
      <BTSelect
        ariaLabel="Hand Use"
        className="w-[180px]"
        value="any"
        options={[{ value: "any", label: "Any" }]}
        onChange={vi.fn()}
      />,
    );

    // The trigger replaces the field the call site laid out, so it must be the
    // flex/grid child itself — not a wrapper's child that the width misses.
    expect(container.firstElementChild).toBe(
      screen.getByRole("button", { name: /Hand Use/ }),
    );
  });

  it("clamps progress values", () => {
    const { rerender } = render(<BTProgressBar percent={150} label="Ready" />);
    expect(screen.getByText("Ready").previousSibling).toHaveStyle({
      width: "100%",
    });
    rerender(<BTProgressBar percent={-10} label="Waiting" />);
    expect(screen.getByText("Waiting").previousSibling).toHaveStyle({
      width: "0%",
    });
  });
});
