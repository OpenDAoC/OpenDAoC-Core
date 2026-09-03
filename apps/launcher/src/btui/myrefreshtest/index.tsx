import "./../shared.css";
import "./../components/tooltip.css";

import "react-toastify/dist/ReactToastify.css";
import { useState } from "react";

function MyRefreshTest() {
  //const stateMarkers = useClientStore((state) => state.stateMarkers);
  //const setStateMarkers = useClientStore((state) => state.setStateMarkers);

  const [showStuff, setShowStuff] = useState(false);

  return (
    <div id="mainBTUI" className="bg-black text-white">
      <button
        className="bg-blue-500 text-white p-2 rounded-md"
        onClick={() => setShowStuff(!showStuff)}
      >
        Show Stuff
      </button>
      {showStuff && <MyTest2 />}
      <div className="text-center ysabeauBold text-lg px-2 py-1 ">Quests</div>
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
export default MyRefreshTest;
