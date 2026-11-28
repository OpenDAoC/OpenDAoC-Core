import { fireEvent, render, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import type { ComponentProps } from "react";
import { LoginForm } from "./LoginViews";

function props(): ComponentProps<typeof LoginForm> {
  return {
    details: { username: "", password: "" },
    autoLoginStatus: "checking",
    onSetUsername: vi.fn(),
    onSetPassword: vi.fn(),
    onLogin: vi.fn(),
    onKeyDown: vi.fn(),
    setAutoLoginStatus: vi.fn(),
    serverStats: { loaded: true, status: "Online" },
    version: "test",
    onMinimize: vi.fn(),
    onClose: vi.fn(),
    error: "",
    onClearError: vi.fn(),
    onRequestPasswordReset: vi.fn(),
    onConfirmPasswordReset: vi.fn(),
  };
}

describe("login startup failures", () => {
  it.each([
    "This account does not exist. Please register first.",
    "Wrong username or password.",
  ])("links missing accounts to registration for response: %s", (error) => {
    render(<LoginForm {...props()} autoLoginStatus="failed" error={error} />);
    expect(screen.getByRole("alert")).toHaveTextContent(
      "This account does not exist. Please register first.",
    );
    expect(
      screen.getByRole("link", { name: "Register an account" }),
    ).toHaveAttribute(
      "href",
      "https://blackthorn-daoc.com/account?createAccount=true",
    );
  });

  it("keeps incorrect-password errors separate from missing accounts", () => {
    render(
      <LoginForm
        {...props()}
        autoLoginStatus="failed"
        error="Your password is incorrect"
      />,
    );
    expect(screen.getByRole("alert")).toHaveTextContent(
      "Your password is incorrect",
    );
    expect(
      screen.queryByRole("link", { name: "Register an account" }),
    ).not.toBeInTheDocument();
  });

  it("shows the actual login stage instead of labelling every wait as credentials", () => {
    render(
      <LoginForm {...props()} loginProgress="Connecting to live updates…" />,
    );
    expect(screen.getByText("Connecting to live updates…")).toBeInTheDocument();
    expect(screen.queryByText(/Checking credentials/)).not.toBeInTheDocument();
  });
  it("shows a file failure and retry while automatic login is checking", () => {
    const retry = vi.fn();
    const { rerender } = render(
      <LoginForm
        {...props()}
        clientVerificationError="Download was incomplete."
        onRetryClientVerification={retry}
      />,
    );
    expect(screen.getByRole("alert")).toHaveTextContent(
      "Download was incomplete.",
    );
    expect(screen.queryByText(/Checking credentials/)).not.toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Retry File Check" }));
    expect(retry).toHaveBeenCalledOnce();
    rerender(<LoginForm {...props()} />);
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    expect(screen.getByText(/Checking credentials/)).toBeInTheDocument();
  });

  it("hides the file verification failure when the main server is offline", () => {
    render(
      <LoginForm
        {...props()}
        serverStats={{ loaded: true, status: "Offline" }}
        clientVerificationError="The connection to the game file server timed out."
      />,
    );
    expect(
      screen.queryByLabelText("Game file verification error details"),
    ).not.toBeInTheDocument();
    expect(screen.getByText(/Checking credentials/)).toBeInTheDocument();
  });

  it("disables sign in while the main server is offline", () => {
    const onLogin = vi.fn();
    const onKeyDown = vi.fn();
    render(
      <LoginForm
        {...props()}
        autoLoginStatus="failed"
        onLogin={onLogin}
        onKeyDown={onKeyDown}
        serverStats={{ loaded: true, status: "Offline" }}
      />,
    );

    const signIn = screen.getByRole("button", { name: "Sign In" });
    expect(signIn).toBeDisabled();
    fireEvent.click(signIn);
    fireEvent.keyDown(screen.getByPlaceholderText("Password"), {
      key: "Enter",
    });
    expect(onLogin).not.toHaveBeenCalled();
    expect(onKeyDown).not.toHaveBeenCalled();
  });

  it("explains a possible antivirus block when the server cannot be reached", () => {
    render(
      <LoginForm
        {...props()}
        autoLoginStatus="failed"
        serverStats={{ loaded: true, status: "Offline", unreachable: true }}
      />,
    );

    expect(screen.getByRole("status")).toHaveTextContent(
      /antivirus or firewall/,
    );
    expect(screen.getByText("Can’t reach Blackthorn")).toBeInTheDocument();
  });

  it("does not blame antivirus when the server reports it is offline", () => {
    render(
      <LoginForm
        {...props()}
        autoLoginStatus="failed"
        serverStats={{ loaded: true, status: "Offline" }}
      />,
    );

    expect(screen.queryByText(/antivirus/)).not.toBeInTheDocument();
    expect(screen.getByText("Blackthorn is Offline")).toBeInTheDocument();
  });

  it("hides the auto-login network failure while the main server is offline", () => {
    render(
      <LoginForm
        {...props()}
        autoLoginStatus="failed"
        error="Login failed while checking credentials. Check your connection and try again."
        serverStats={{ loaded: true, status: "Offline" }}
      />,
    );

    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Sign In" })).toBeDisabled();
  });

  it("keeps the file failure visible when automatic login finishes", () => {
    render(
      <LoginForm
        {...props()}
        autoLoginStatus="failed"
        clientVerificationError="Cannot write game files."
      />,
    );
    expect(screen.getByRole("alert")).toHaveTextContent(
      "Cannot write game files.",
    );
    expect(screen.getByRole("button", { name: "Sign In" })).toBeInTheDocument();
  });

  it("does not hide a startup error behind checking credentials", () => {
    render(<LoginForm {...props()} error="Launcher initialization failed." />);
    expect(
      screen.getByText("Launcher initialization failed."),
    ).toBeInTheDocument();
    expect(screen.queryByText(/Checking credentials/)).not.toBeInTheDocument();
  });
});
