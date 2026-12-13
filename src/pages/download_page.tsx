import Download from "../components/download";

export default function DownloadPage() {
  return (
    <section className="w-[90%] sm:w-[80%] md:max-w-[70%] lg:max-w-[60%] min-h-[calc(100dvh-80px)] mx-auto pt-16 sm:pt-28 lg:pt-50 pb-10 flex flex-col gap-6 sm:gap-8 lg:gap-10">
      <h1 className="text-2xl sm:text-3xl font-[700] text-accent">
        Get C#Studio
      </h1>
      <div className="flex flex-col gap-4">
        <h3 className="text-lg sm:text-xl font-[600]">
          How to install on any Distro
        </h3>
        <ol className="list-decimal pl-6 flex flex-col gap-4 text-base marker:text-accent">
          <li>Download the latest .run file</li>
          <li>
            Make it executable in your terminal:
            <code className="block mt-2 overflow-x-auto whitespace-pre text-accent text-sm font-mono">
              {"$ chmod +x <latest-version>.run"}
            </code>
          </li>
          <li>
            Run the installer:
            <code className="block mt-2 overflow-x-auto whitespace-pre text-accent text-sm font-mono">
              {"$ ./<latest-version>.run"}
            </code>
          </li>
        </ol>
      </div>
      <Download />
    </section>
  );
}
