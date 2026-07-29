export function BackgroundImages() {
  return (
    <>
      <div className="launcherBg z-[-2] rounded-lg absolute inset-0 w-full h-full"></div>
      <img
        id="f1"
        src={"/test/DarkMid.webp"}
        className="fadein z-[-1] absolute inset-0 w-full h-full"
        decoding="async"
        fetchPriority="high"
        alt=""
      />
      <img
        id="f2"
        src={"/test/Jord3.webp"}
        className="fadein z-[-1] absolute inset-0 w-full h-full"
        loading="lazy"
        decoding="async"
        alt=""
      />
      <img
        id="f3"
        src={"/test/Camelot.webp"}
        className="fadein z-[-1] absolute inset-0 w-full h-full"
        loading="lazy"
        decoding="async"
        alt=""
      />
      <img
        id="f4"
        src={"/test/hib0.webp"}
        className="fadein z-[-1] absolute inset-0 w-full h-full"
        loading="lazy"
        decoding="async"
        alt=""
      />
      <img
        id="f5"
        src={"/test/Mid1.webp"}
        className="fadein z-[-1] absolute inset-0 w-full h-full"
        loading="lazy"
        decoding="async"
        alt=""
      />
      <img
        id="f6"
        src={"/test/Alb0.webp"}
        className="fadein z-[-1] absolute inset-0 w-full h-full"
        loading="lazy"
        decoding="async"
        alt=""
      />
    </>
  );
}
