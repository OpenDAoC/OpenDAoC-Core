import "./../shared.css";
import "./../components/tooltip.css";
import { useEffect, useState } from "react";

//type RealmXZones = Map<number, Map<number, MapZone>>;

function MyTest() {
  // States to control the glow intensities for different layers
  const [primaryGlow, setPrimaryGlow] = useState(0);
  const [secondaryGlow, setSecondaryGlow] = useState(0);

  // Animation effect for the multi-layered glow
  useEffect(() => {
    // Primary glow animation (golden) - reduced max intensity
    const primaryInterval = setInterval(() => {
      setPrimaryGlow((prev) => (prev >= 15 ? 0 : prev + 0.3));
    }, 40);

    // Secondary glow animation (blue) with offset timing - reduced max intensity
    const secondaryInterval = setInterval(() => {
      setSecondaryGlow((prev) => (prev >= 12 ? 0 : prev + 0.4));
    }, 50);

    return () => {
      clearInterval(primaryInterval);
      clearInterval(secondaryInterval);
    };
  }, []);

  // Enhanced CSS for the multi-layered glowing effect - reduced opacity and intensity
  const glowStyle = {
    filter: `
      drop-shadow(0 0 ${primaryGlow}px rgba(255, 215, 0, 0.6)) 
      drop-shadow(0 0 ${secondaryGlow}px rgba(30, 144, 255, 0.4)) 
      drop-shadow(0 0 5px rgba(255, 255, 255, 0.3))
    `,
    transition: "filter 0.3s ease-out",
    transform: `scale(${1 + Math.sin(primaryGlow * 0.1) * 0.015})`,
    animation: "pulse 5s infinite ease-in-out",
  };

  // Add a keyframe animation for the pulse effect
  const keyframes = `
    @keyframes pulse {
      0% { opacity: 0.9; }
      50% { opacity: 1; }
      100% { opacity: 0.9; }
    }
  `;

  const [showStuff, setShowStuff] = useState(false);
  return (
    <div id="mainBTUI" className="bg-black p-8">
      <div className="text-white text-3xl">Helloassafdsfas</div>
      <button
        className="bg-blue-500 text-white p-2 rounded-md"
        onClick={() => setShowStuff(!showStuff)}
      >
        Show Stuff
      </button>
      {showStuff && <MyTest2 />}
      <style>{keyframes}</style>
      <div className="relative inline-block">
        <img
          src="/client/maps/objects/AlbionBorderKeep.webp"
          style={glowStyle}
          alt="Albion Border Keep"
          className="relative z-10"
        />
        <div
          className="absolute inset-0 z-0"
          style={{
            background: `radial-gradient(circle, rgba(255,215,0,0.15) ${primaryGlow}%, transparent 60%)`,
            filter: `blur(${3 + primaryGlow / 4}px)`,
            opacity: 0.5,
            transform: "scale(1.1)",
            transition: "all 0.4s ease-in-out",
          }}
        />
      </div>
    </div>
  );
}
function MyTest2() {
  return (
    <div>
      <div className="text-white text-3xl">MyTest2</div>
      <div className="text-white text-3xl">MyTesft2</div>
    </div>
  );
}
export default MyTest;
