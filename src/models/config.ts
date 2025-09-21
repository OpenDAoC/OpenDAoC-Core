export interface KeyBindings {
    craft: string;
    map: string;
    journal: string;
}

export interface Config {
    gamePath: string;
    lastPatchVersion?: string;
    devMode: boolean;
    autoLogin: boolean;
    keyBindings?: {
        craft: string;
        map: string;
        journal: string;
    };
}
