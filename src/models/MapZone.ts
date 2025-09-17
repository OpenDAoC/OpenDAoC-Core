
export interface MapZone {
    ZoneID: number;
    ZoneName: string;
    Realm: number;
    OffsetX: number;
    OffsetY: number;
    //hasMapFile: boolean; 
    RegionID: number;
    IsFrontiers?: boolean;
    ZoneType?: string;
    MapFixStartX?: number;
    MapFixStartY?: number;
    MapFixWidth?: number;
    color?: string;
}
