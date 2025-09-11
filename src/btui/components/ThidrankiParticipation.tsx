import { useEffect, useMemo, useState } from "react";
import { PlayerInfo } from "../api/player";
import { useInterval } from "../../hooks/useInterval";



interface Props { 
    playerInfo: PlayerInfo;
}


// Participation countdown component
interface ParticipationCountdownProps {
    currentGameLoopTime: number;
    thidParticipationNextTick: number;
  }
  
  const ParticipationCountdown: React.FC<ParticipationCountdownProps> = ({
    currentGameLoopTime,
    thidParticipationNextTick,
  }) => {
    const [timeLeft, setTimeLeft] = useState<number>(0);
    const [baseTime, setBaseTime] = useState<number>(0);
    const [startTime, setStartTime] = useState<number>(0);
  
    // Initialize the countdown when props change
    useEffect(() => {
      const initialDiff = thidParticipationNextTick - currentGameLoopTime;
      const initialSeconds = Math.max(0, Math.floor(initialDiff / 1000));
      const now = Date.now();
  
      setTimeLeft(initialSeconds);
      setBaseTime(initialSeconds);
      setStartTime(now);
    }, [currentGameLoopTime, thidParticipationNextTick]);
  
    // Use the useInterval hook for the countdown logic
    useInterval(() => {
      const currentTime = Date.now();
      const elapsedSeconds = Math.floor((currentTime - startTime) / 1000);
      let newTimeLeft = Math.max(0, baseTime - elapsedSeconds);
  
      // If timer hits 0, reset to 5 minutes (300 seconds)
      if (newTimeLeft === 0) {
        setBaseTime(300); // 5 minutes
        setStartTime(currentTime);
        newTimeLeft = 300;
      }
  
      console.log(
        `[Map] newTimeLeft: ${newTimeLeft} baseTime: ${baseTime} elapsedSeconds: ${elapsedSeconds} currentTime: ${currentTime} startTime: ${startTime}`,
      );
      setTimeLeft(newTimeLeft);
    }, 1000);
  
    const formatTime = (seconds: number): string => {
      const minutes = Math.floor(seconds / 60);
      const remainingSeconds = seconds % 60;
      return `${minutes.toString().padStart(2, "0")}:${remainingSeconds
        .toString()
        .padStart(2, "0")}`;
    };
  
    return (
      <div className="text-white text-sm ysabeauBold" title="Until your next reward">
        {formatTime(timeLeft)}
      </div>
    );
  };
export default function ThidrankiParticipation({ playerInfo }: Props) {

    return (
        <div className="w-full px-2 py-1">
            <div className="frameminimal2 text-[#E7C888] p-2 px-4 pb-4 mb-4 rounded-lg  w-full">
                <div className="flex justify-between items-center w-full mb-2 pr-[15px] ">
                    <div className="text-3xl text-center ysabeauBold text-[#E7C888]">
                        Participation
                    </div>
                    <ParticipationCountdown
                        currentGameLoopTime={
                            playerInfo?.currentGameLoopTime || 0
                        }
                        thidParticipationNextTick={
                            playerInfo?.thidParticipationNextTick ||
                            0
                        }
                    />
                </div>

                <div className="border-2 border-[#5c452e] rounded-md p-1  mb-4">
                    <div className="relative bg-[#2a2da2a]  rounded-md h-6">
                        <div
                            className="redbar h-full rounded-l-md trans"
                            style={{
                                width:
                                    (playerInfo?.thidParticipationEffort ||
                                        0) + "%",
                            }}
                        ></div>
                        <div className="absolute inset-0 flex items-center justify-end pr-3 text-2xl ysabeauBold text-[#E7C888] ">
                            {
                                playerInfo?.thidParticipationEffort
                            }
                        </div>
                    </div>
                </div>

                <div className="space-y-2 ysabeauBold  text-lg pr-[18px]">
                    <div className="flex items-center justify-between">
                        <div className="flex items-center gap-3">
                            <div className="icon-sword"></div>
                            <span className=" textshadow -mt-2 ">
                                Killing a Player
                            </span>
                        </div>
                        <span className=" font-semibold">
                            +20
                        </span>
                    </div>

                    <div className="flex items-center justify-between">
                        <div className="flex items-center gap-3">
                            <div className="icon-skull"></div>
                            <span className=" textshadow -mt-2  ml-[3px]">
                                Dying in Action
                            </span>
                        </div>
                        <span className=" font-semibold">
                            +10
                        </span>
                    </div>

                    <div className="flex items-center justify-between">
                        <div className="flex items-center gap-3">
                            <div className="icon-helmet"></div>
                            <span className=" textshadow -mt-2  -ml-px">
                                Killing a Guard
                            </span>
                        </div>
                        <span className="font-semibold">
                            +5
                        </span>
                    </div>
                </div>
            </div>
        </div>
    )

}
