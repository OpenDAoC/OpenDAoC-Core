import "../src/styles.css";
import "../src/btui/shared.css";
import "../src/btui/components/tooltip.css";

import type { Preview } from "@storybook/react-vite";
import { mswLoader } from "msw-storybook-addon/csf3";
import { handlers } from "../src/test/mocks/handlers";

const preview: Preview = {
  loaders: [mswLoader()],
  parameters: {
    layout: "fullscreen",
    msw: handlers,
  },
};

export default preview;
