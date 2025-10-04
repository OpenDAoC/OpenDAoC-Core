import { open } from '@tauri-apps/plugin-shell';
import { getCharacterClassName } from "../../data/CharacterClasses.ts";

interface LinkMessage {
    Link: string;
    Param?: string;
}

const LINK_URLS = {
    wiki: "https://blackthorn-daoc.com/wiki",
    discord: "https://discord.gg/sFmA5zqHZ4",
    rules: "https://blackthorn-daoc.com/rules",
    herald: "https://herald.blackthorn-daoc.com/",
    charbuilder: "https://blackthorn-daoc.com/class"
} as const;

//export const openWindow = async (dto: Dto, extraData?: any) => {

export const handleOpenLink = async (data: LinkMessage) =>
{
    if (!data.Link) 
    {
        console.warn("[OpenLinkHandler] Message received without Link property");
        return;
    }

    console.debug(`[OpenLinkHandler] Opening link: ${data.Link}`);

    try
    {
        const linkType = data.Link.toLowerCase();
        switch (linkType) 
        {
            case "discord":
                open(LINK_URLS.discord);
                break;
            case "wiki":
                open(LINK_URLS.wiki);
                break;
            case "rules":
                open(LINK_URLS.rules);
                break;
            case "herald":
                open(LINK_URLS.herald);
                break;
            case "charbuilder":
                let baseUrl = LINK_URLS.charbuilder;
                if (data.Param) 
                {
                    const classId = parseInt(data.Param);
                    const className = getCharacterClassName(classId);
                    if (className) 
                    {
                        let classSpecificUrl = `${baseUrl}/${className}`;
                        open(classSpecificUrl);
                        return;
                    }
                }
                open(baseUrl);
                break;
            default:
                console.warn(`[OpenLinkHandler] Unknown link type: ${data.Link}`);
        } 
    }
    catch (error) 
    {
        console.error(`[OpenLinkHandler] Failed to open link: ${error}`);
    }
}