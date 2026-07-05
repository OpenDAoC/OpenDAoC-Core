import "../src/styles.css";
import "../src/btui/shared.css";
import "../src/btui/components/tooltip.css";

import type { Preview } from "@storybook/react-vite";

const preview: Preview = {
  parameters: {
    layout: "fullscreen",
  },
};

export default preview;
