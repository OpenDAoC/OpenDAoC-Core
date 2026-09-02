const DEV_USERNAME_SUFFIX = "_dev";

const FORBIDDEN_USERNAME_CHARS = /[,\.\-_*\+~#':;?`!"$%&/()=]/;
const FORBIDDEN_USERNAME_EXTRA_CHARS = /[\u00A7\u00B4]/;

export const stripLauncherDevSuffix = (username: string): string =>
  username.endsWith(DEV_USERNAME_SUFFIX)
    ? username.slice(0, -DEV_USERNAME_SUFFIX.length)
    : username;

export const validateLauncherUsername = (username: string): string | null => {
  if (!username) {
    return "Enter username and password";
  }

  if (username.includes("@")) {
    return "Enter username and password. No @ symbols allowed.";
  }

  if (username.includes(" ")) {
    return "Enter username and password. No spaces allowed";
  }

  const usernameWithoutDevSuffix = stripLauncherDevSuffix(username);

  if (!usernameWithoutDevSuffix) {
    return "Enter username and password";
  }

  if (
    FORBIDDEN_USERNAME_CHARS.test(usernameWithoutDevSuffix) ||
    FORBIDDEN_USERNAME_EXTRA_CHARS.test(usernameWithoutDevSuffix)
  ) {
    return "Enter username and password. Username may only use letters and numbers.";
  }

  return null;
};
