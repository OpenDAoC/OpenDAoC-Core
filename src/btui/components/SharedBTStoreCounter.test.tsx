import { fireEvent, render, screen } from "@testing-library/react";

import { replaceBTStoreState } from "../hooks/useBTStore";
import SharedBTStoreCounter from "./SharedBTStoreCounter";

describe("SharedBTStoreCounter", () => {
  beforeEach(() => replaceBTStoreState({}));

  it("increments through the shared mutation-recipe API", () => {
    render(<SharedBTStoreCounter />);

    fireEvent.click(
      screen.getByRole("button", {
        name: "Increment shared BTStore counter",
      }),
    );

    expect(screen.getByText("Shared counter: 1")).toBeInTheDocument();
  });
});
