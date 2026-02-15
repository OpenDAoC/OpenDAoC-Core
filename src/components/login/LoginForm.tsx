import DAoCButton from "../../btui/components/DAoCButton";

interface LoginFormProps {
  details: { username: string; password: string };
  autoLoginStatus: "checking" | "failed" | "succeeded";
  setUsername: (username: string) => void;
  setPassword: (password: string) => void;
  handleKeyDown: (e: React.KeyboardEvent) => void;
  onLogin: () => void;
}

export function LoginForm({
  details,
  autoLoginStatus,
  setUsername,
  setPassword,
  handleKeyDown,
  onLogin,
}: LoginFormProps) {
  if (autoLoginStatus === "checking") {
    return (
      <div className="text-white flex flex-col items-center">
        <div className="text-lg mb-2">Checking saved login...</div>
        <div className="text-xs text-neutral-300">
          If you don&apos;t have a saved login, you&apos;ll be prompted next.
        </div>
      </div>
    );
  }

  return (
    <>
      <input
        value={details.username}
        onChange={(e) => setUsername(e.target.value)}
        onKeyDown={handleKeyDown}
        className="border border-black rounded-sm px-2 py-2 mb-2 bg-neutral-900 text-white w-96"
        placeholder="Account Name"
      />
      <input
        type="password"
        value={details.password}
        onChange={(e) => setPassword(e.target.value)}
        onKeyDown={handleKeyDown}
        className="border border-black rounded-sm px-2 py-2 bg-neutral-900 text-white w-96"
        placeholder="Account Password"
      />
      <div className=" my-8 flex flex-col justify-center items-center">
        <DAoCButton onClick={onLogin} className="w-64 py-2 text-xl">
          Login
        </DAoCButton>
      </div>
    </>
  );
}
