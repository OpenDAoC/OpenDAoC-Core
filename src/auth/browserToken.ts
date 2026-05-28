let browserToken: string | undefined;

export const getBrowserBTToken = () => browserToken;

export const setBrowserBTToken = (token: string | undefined) => {
  browserToken = token;
};
