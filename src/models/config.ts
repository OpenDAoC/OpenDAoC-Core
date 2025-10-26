export interface KeyBindings {
    craft: string;
    map: string;
    journal: string;
}

export enum LogFilter {
    /// A level lower than all log levels.
    Off = "OFF",
    /// Corresponds to the `Error` log level.
    Error = "ERROR",
    /// Corresponds to the `Warn` log level.
    Warn = "WARN",
    /// Corresponds to the `Info` log level.
    Info = "INFO",
    /// Corresponds to the `Debug` log level.
    Debug = "DEBUG",
    /// Corresponds to the `Trace` log level.
    Trace = "TRACE",
}

export interface DevOptions {
    logLevel: LogFilter;
    localServer: boolean;
}

export interface LoginOptions {
    token?: string;
    autoLogin: boolean;
    character?: string;
    realm?: number;
}

export interface Config {
    gamePath: string;
    lastPatchVersion?: string;
    devOptions: DevOptions;
    loginOptions: LoginOptions;
    keyBindings: {
        craft: string;
        map: string;
        journal: string;
    };
    autoLogin?: boolean;
}
