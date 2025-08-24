


interface Props {
    bubbleCount: number;
}

const expBubbles = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
export default function EnhanceBar({ bubbleCount }: Props) {

    const bubbleWidth = 100 / bubbleCount;  //2 = 50, 100.   3 = 33, 66, 100
    return (
        <div className=" relative w-[200px]">
            <div className=" alignMiddle absolute left-0  w-full h-[1px] bg-red-500"></div>
            {expBubbles.map((bubble) => {
                if (bubble <=  bubbleCount) {
                    return (
                        <img src={"/client/exp_full.png"} key={bubble} style={{left: bubble * bubbleWidth + "%"}} className={`alignMiddle absolute left-[${bubble * 10}%] rounded-full w-[8px] h-[6px]`} />
                    )
                }
                return null;
            })}
        </div>
    )

}
