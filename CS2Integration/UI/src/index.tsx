import { ModRegistrar } from "cs2/modding";
import { RegionButton } from "region-panel";

// A throw here would skip every other mod's registrar after this one: keep it contained.
const register: ModRegistrar = (moduleRegistry) => {
    try {
        moduleRegistry.append("GameTopLeft", RegionButton);
    } catch (e) {
        console.error("RegionsCS2Integration: could not add the Region button", e);
    }
};

export default register;
