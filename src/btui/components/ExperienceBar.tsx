interface Props {
  expPercentage: number;
}

const expBubbles = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
export default function ExperienceBar({ expPercentage }: Props) {
  return (
    <div className="flex justify-start items-start flex-col">
      <div className="flex justify-start items-center gap-1 bg-black rounded-md p-[1px]">
        {expBubbles.map((bubble) => {
          if (bubble <= expPercentage * 0.1) {
            return (
              <img
                src={"/client/exp_full.webp"}
                key={bubble}
                className={` rounded-full w-[8px] h-[6px]`}
              />
            );
          }
          return (
            <img
              src={"/client/exp_empty.webp"}
              key={bubble}
              className={`rounded-full w-[8px] h-[6px]`}
            />
          );
        })}
      </div>

      <div className="mt-[1px] relative">
        <div
          className={`bg-[#8184D3] h-[1px] z-10`}
          style={{ width: `${120 * ((expPercentage * 0.1) % 1)}px` }}
        ></div>
        <div
          className={`bg-[#1D1FB2] h-[1px] w-[120px] z-10`}
          style={{ width: `${120 * ((expPercentage * 0.1) % 1)}px` }}
        ></div>
        <div
          className={`bg-[#3F43BE] h-[1px] w-[120px] z-10`}
          style={{ width: `${120 * ((expPercentage * 0.1) % 1)}px` }}
        ></div>
        <div
          className={`absolute left-0 top-0 bg-black h-[3px] z-0`}
          style={{
            width: `${120 - 120 * ((expPercentage * 0.1) % 1)}px`,
            left: `${120 * ((expPercentage * 0.1) % 1)}px`,
          }}
        ></div>
      </div>
    </div>
  );
}
