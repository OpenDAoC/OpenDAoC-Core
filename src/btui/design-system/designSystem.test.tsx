import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { BTButton, BTProgressBar, BTTabs } from "./index";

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
