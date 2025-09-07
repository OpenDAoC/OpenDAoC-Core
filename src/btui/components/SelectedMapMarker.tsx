import {  EntityInfluence } from "../api/player";
import { MapMarker,  } from "../../models/Quest";
import { MapMarkerType } from "./MapMarker";

/*
interface ReputationTier {
    name: string;
    tier: number;
    minInfluence: number;
    requiresLoyalty: boolean;
    colorClass: string;
}8*/
/*
const REPUTATION_TIERS: ReputationTier[] = [
    { name: "LordProtector", tier: 5, minInfluence: 250, requiresLoyalty: true, colorClass: "text-purple-300" },
    { name: "Noble", tier: 4, minInfluence: 200, requiresLoyalty: true, colorClass: "text-purple-400" },
    { name: "Patron", tier: 3, minInfluence: 150, requiresLoyalty: false, colorClass: "text-blue-400" },
    { name: "Steward", tier: 2, minInfluence: 100, requiresLoyalty: false, colorClass: "text-green-400" },
    { name: "Adventurer", tier: 1, minInfluence: 50, requiresLoyalty: false, colorClass: "text-yellow-400" },
    { name: "Stranger", tier: 0, minInfluence: 0, requiresLoyalty: false, colorClass: "text-gray-300" },
    { name: "Outlaw", tier: -1, minInfluence: -Infinity, requiresLoyalty: false, colorClass: "text-red-400" },
];*/

interface Props {
    mapMarker?: MapMarker; 
    getInfluence?: (name: string) => EntityInfluence | undefined;
}

export default function SelectedMapMarker({ mapMarker, getInfluence }: Props) {
 
   
   
    if (!mapMarker) {
        return null;
    }
    switch (mapMarker.type) {
        case MapMarkerType.Keep:
            return (
                <div className="">
                    Keep {mapMarker.name}
                </div>
            )
        case MapMarkerType.Town:
            const influenceData = getInfluence?.(mapMarker.name) || null;
            const reputation = influenceData?.value || 0;
            const tier = influenceData?.tier || "Stranger";
          //  const tierValue = influenceData?.tierValue || 0;
            
            // Calculate progress within current tier (each tier is 50 points)
            let tierProgress = 0;
            if (reputation >= 0) {
                // Calculate which 50-point range we're in and progress within that range
                const tierRemainder = reputation % 50;
                tierProgress = Math.min(100, Math.floor((tierRemainder / 50) * 100));
            }
            
            // Determine reputation level color based on tier
            let levelColor = "text-gray-400";
            switch (tier.toLowerCase()) {
                case "lordprotector":
                    levelColor = "text-purple-300";
                    break;
                case "noble":
                    levelColor = "text-purple-400";
                    break;
                case "patron":
                    levelColor = "text-blue-400";
                    break;
                case "steward":
                    levelColor = "text-green-400";
                    break;
                case "adventurer":
                    levelColor = "text-yellow-400";
                    break;
                case "stranger":
                    levelColor = "text-gray-300";
                    break;
                case "outlaw":
                    levelColor = "text-red-400";
                    break;
                default:
                    levelColor = "text-gray-400";
            }

            return (
                <div className="bg-neutral-900 border border-black border-opacity-50 rounded-md p-3">
                    <div className="flex items-center gap-3 mb-3">
                        <div className="w-8 h-8 flex items-center justify-center bg-black border border-neutral-700 rounded-sm">
                            <svg className="w-5 h-5 text-yellow-300" fill="currentColor" viewBox="0 0 20 20">
                                <path fillRule="evenodd" d="M2.166 4.999A11.954 11.954 0 0010 1.944 11.954 11.954 0 0017.834 5c.11.65.166 1.32.166 2.001 0 5.225-3.34 9.67-8 11.317C5.34 16.67 2 12.225 2 7c0-.682.057-1.35.166-2.001zm11.541 3.708a1 1 0 00-1.414-1.414L9 10.586 7.707 9.293a1 1 0 00-1.414 1.414l2 2a1 1 0 001.414 0l4-4z" clipRule="evenodd" />
                            </svg>
                        </div>
                        <div className="flex-1">
                            <div className="text-gray-300 text-sm ysabeau uppercase tracking-wider">
                                Reputation
                            </div>
                            <div className={`text-sm ysabeauBold ${levelColor}`}>
                                {tier}
                            </div>
                        </div>
                        <div className="text-yellow-300 text-xl ysabeauBold">
                            {reputation}
                        </div>
                    </div>
                    
                    <div className="relative">
                        <div className="w-full bg-black border border-neutral-800 rounded-sm h-3 overflow-hidden">
                            <div 
                                className="h-full bg-gradient-to-r from-yellow-600 to-yellow-300 transition-all duration-500 ease-out"
                                style={{ width: `${tierProgress}%` }}
                            />
                        </div>
                        <div className="absolute inset-0 bg-gradient-to-r from-transparent via-yellow-300/20 to-transparent rounded-sm opacity-50"></div>
                    </div>
                </div>
            )
    }

    return (
        <div className="">
            Unsupported {mapMarker.type}
        </div>
    )

}
