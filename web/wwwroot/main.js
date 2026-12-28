import { dotnet } from "./_framework/dotnet.js";

globalThis.nugetRoute = () => location.hash.slice(1);
globalThis.nugetOpen = (id, version) => window.open("#" + id + "/" + version, "_blank", "noopener");

const loading = document.getElementById("loading");
try {
    const runtime = await dotnet.create();
    await runtime.runMain(runtime.getConfig().mainAssemblyName, []);
    loading.remove();
} catch (error) {
    loading.textContent = "Could not start NuGet Desktop. Reload to try again.";
    console.error(error);
}
