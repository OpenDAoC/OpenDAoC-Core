type EmblemPattern = "X Form" | "Split" | "V Form" | "Main Color Only";

interface EmblemBackgroundInfo {
  primaryColor: string;
  secondaryColor: string;
  pattern: EmblemPattern;
}

interface EmblemDetails {
  guildId: number;
  logoId: number;
  patternId: number;
  primaryColorId: number;
  secondaryColorId: number;
  imagePath: string;
  background: EmblemBackgroundInfo;
}

interface GuildEmblemProps {
  emblem?: number | null;
  className?: string;
  fallbackLabel?: string;
}

const primaryColors: Record<number, string> = {
  0: "a90003",
  1: "590000",
  2: "630460",
  3: "440e62",
  4: "0000a8",
  5: "0c366f",
  6: "094e5b",
  7: "387989",
  8: "066627",
  9: "074a33",
  10: "4b590a",
  11: "8f7200",
  12: "6a4e14",
  13: "663a06",
  14: "4b4b4b",
  15: "740044",
};

const secondaryColors: Record<number, string> = {
  0: "cdc89e",
  1: "aea186",
  2: "9a9a9a",
  3: "ebe861",
  4: "e4b554",
  5: "87c482",
  6: "8fa2cc",
  7: "9888a5",
};

const patterns: Record<number, EmblemPattern> = {
  0: "X Form",
  1: "Split",
  2: "V Form",
  3: "Main Color Only",
};

export const getEmblemFilename = (logo: number): string | null => {
  const padded = (value: number) => value.toString().padStart(3, "0");

  if (logo >= 1 && logo <= 40) {
    return `b_emblem_${padded(logo)}.webp`;
  }
  if (logo >= 41 && logo <= 80) {
    return `n_emblem_${padded(logo - 40)}.webp`;
  }
  if (logo >= 81 && logo <= 120) {
    return `h_emblem_${padded(logo - 80)}.webp`;
  }
  if (logo === 121) {
    return "b_emblem_guard.png";
  }
  if (logo === 122) {
    return "h_emblem_guard.png";
  }
  if (logo === 123) {
    return "n_emblem_guard.png";
  }
  if (logo >= 124 && logo <= 148) {
    return `b_emblem_${padded(logo - 123 + 40)}.webp`;
  }
  if (logo >= 149 && logo <= 173) {
    return `h_emblem_${padded(logo - 148 + 40)}.webp`;
  }
  if (logo >= 174 && logo <= 198) {
    return `n_emblem_${padded(logo - 173 + 40)}.webp`;
  }
  if (logo >= 199 && logo <= 217) {
    return `b_emblem_${padded(logo - 198 + 65)}.webp`;
  }
  if (logo >= 218 && logo <= 236) {
    return `n_emblem_${padded(logo - 217 + 65)}.webp`;
  }
  if (logo >= 237 && logo <= 255) {
    return `h_emblem_${padded(logo - 236 + 65)}.webp`;
  }

  return null;
};

export const getEmblemDetails = (
  emblemId?: number | null,
): EmblemDetails | null => {
  if (!emblemId) {
    return null;
  }

  const logoId = (emblemId & 0x1fe00) >> 9;
  const patternId = (emblemId & 0x0180) >> 7;
  const primaryColorId = (emblemId & 0x0078) >> 3;
  const secondaryColorId = emblemId & 0x0007;
  const imagePath = getEmblemFilename(logoId);
  const primaryColor = primaryColors[primaryColorId];
  const secondaryColor = secondaryColors[secondaryColorId];
  const pattern = patterns[patternId];

  if (!imagePath || !primaryColor || !secondaryColor || !pattern) {
    return null;
  }

  return {
    guildId: emblemId,
    logoId,
    patternId,
    primaryColorId,
    secondaryColorId,
    imagePath,
    background: {
      primaryColor,
      secondaryColor,
      pattern,
    },
  };
};

function GuildEmblem({
  emblem,
  className = "w-[46px] h-[69px]",
  fallbackLabel = "?",
}: GuildEmblemProps) {
  const details = getEmblemDetails(emblem);

  if (!details) {
    return (
      <div
        className={`${className} shrink-0 border border-amber-200/25 bg-black/25 flex items-center justify-center text-amber-100 ysabeauBold`}
      >
        {fallbackLabel.charAt(0).toUpperCase()}
      </div>
    );
  }

  const { primaryColor, secondaryColor, pattern } = details.background;

  return (
    <svg
      className={`${className} shrink-0 drop-shadow-[0_2px_6px_rgba(0,0,0,0.55)]`}
      xmlns="http://www.w3.org/2000/svg"
      viewBox="0 0 150 225"
      role="img"
      aria-label="Guild emblem"
    >
      {pattern === "Main Color Only" && (
        <polygon
          points="75,0 0,0 0,81.4 0,166.6 75,225 150,166.6 150,81.4 150,0"
          fill={`#${primaryColor}`}
        />
      )}

      {(pattern === "X Form" || pattern === "Split") && (
        <>
          <polygon
            points="75,0 0,0 0,81.4 0,166.6 75,225 150,166.6 150,81.4 150,0"
            fill={`#${primaryColor}`}
          />
          <polygon
            points="0 81.4 0 166.6 75 225 75 81.4 0 81.4"
            fill={`#${secondaryColor}`}
          />
          <rect
            x="0"
            y="0"
            width="75"
            height="81.4"
            fill={`#${secondaryColor}`}
          />
          <polygon
            points="75 225 150 166.6 150 81.4 75 81.4 75 225"
            fill={
              pattern === "X Form" ? `#${secondaryColor}` : `#${primaryColor}`
            }
          />
          <rect
            x="75"
            y="0"
            width="75"
            height="81.4"
            fill={`#${primaryColor}`}
          />
        </>
      )}

      {pattern === "V Form" && (
        <>
          <polygon
            points="75,0 0,0 0,81.4 0,166.6 75,225 150,166.6 150,81.4 150,0"
            fill={`#${secondaryColor}`}
          />
          <polygon
            points="75 171 0 81.4 0 109.7 75 199.3 150 109.7 150 81.4 75 171"
            fill={`#${primaryColor}`}
          />
        </>
      )}

      <image
        x="50%"
        y="35%"
        height="100"
        width="100"
        transform="translate(-50,-50)"
        href={`/assets/emblems/${details.imagePath}`}
        style={{ mixBlendMode: "multiply" }}
      />
      <path
        d="M75 0H0v166.6L75 225l75-58.4V0H75Z"
        fill="none"
        stroke="rgba(255,255,255,0.28)"
        strokeWidth="2"
      />
    </svg>
  );
}

export default GuildEmblem;
