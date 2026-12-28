import { vault } from "./vault.js";
import { preferences } from "./preferences.js";
import { dotnet } from "./_framework/dotnet.js";

globalThis.nugetVault = vault;
const store = preferences("NuGetDesktop:" + location.pathname + ":v1");
globalThis.nugetLoad = store.load;
globalThis.nugetSave = store.save;
globalThis.nugetRoute = () => location.hash.slice(1);
globalThis.nugetOpen = (address, id, version) => {
    const source = id && address === "https://api.nuget.org/v3/index.json" ? "" : "/" + encodeURIComponent(address);
    window.open("#" + id + "/" + version + source, "_blank", "noopener");
};

// Avalonia handles context menus and middle clicks inside its canvas.
const app = document.getElementById("app");
app.addEventListener("contextmenu", event => event.preventDefault());
app.addEventListener("mousedown", event => { if (event.button === 1) event.preventDefault(); });

const loading = document.getElementById("loading");
try {
    const runtime = await dotnet.create();
    await runtime.runMain(runtime.getConfig().mainAssemblyName, []);
    loading.remove();
} catch (error) {
    loading.textContent = "Could not start NuGet Desktop. Reload to try again.";
    console.error(error);
}
