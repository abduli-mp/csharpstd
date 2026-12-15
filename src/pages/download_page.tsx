import type { ReactNode } from "react";
import Download from "../components/download";

interface CommandProps {
  children: string;
}

function Command({ children }: CommandProps) {
  const copyCommand = async (): Promise<void> => {
    try {
      await navigator.clipboard.writeText(children);
    } catch (error) {
      console.error("Could not copy command:", error);
    }
  };

  return (
    <div className="flex items-center gap-3 mt-2 px-4 py-3 bg-[#111318] border border-white/10 rounded-lg overflow-x-auto">
      <span className="text-accent font-mono select-none">$</span>

      <code className="flex-1 text-sm font-mono text-gray-200 whitespace-nowrap">
        {children}
      </code>

      <button
        type="button"
        onClick={copyCommand}
        aria-label="Copy command"
        title="Copy command"
        className="shrink-0 text-gray-500 hover:text-accent transition-colors"
      >
        <svg
          xmlns="http://www.w3.org/2000/svg"
          width="16"
          height="16"
          viewBox="0 0 24 24"
          fill="none"
          stroke="currentColor"
          strokeWidth="2"
          strokeLinecap="round"
          strokeLinejoin="round"
        >
          <rect x="8" y="8" width="13" height="13" rx="2" />
          <path d="M16 8V5a2 2 0 0 0-2-2H5a2 2 0 0 0-2 2v9a2 2 0 0 0 2 2h3" />
        </svg>
      </button>
    </div>
  );
}

interface InstallOptionProps {
  title: string;
  description: string;
  commands: string[];
}

function InstallOption({ title, description, commands }: InstallOptionProps) {
  return (
    <div className="flex flex-col gap-1">
      <h4 className="font-semibold">{title}</h4>
      <p className="text-sm opacity-70">{description}</p>

      {commands.map((command) => (
        <Command key={command}>{command}</Command>
      ))}
    </div>
  );
}

export default function DownloadPage() {
  return (
    <section className="w-[90%] sm:w-[80%] md:max-w-[70%] lg:max-w-[60%] min-h-[calc(100dvh-80px)] mx-auto pt-10 sm:pt-20 lg:pt-20 pb-10 flex flex-col gap-8 sm:gap-10">
      <div className="flex flex-col gap-2">
        <h1 className="text-2xl sm:text-3xl font-[700] text-accent">
          Get C#Studio
        </h1>

        <p className="text-sm sm:text-base opacity-70">
          Download C#Studio for Linux and start building your C# projects.
        </p>
      </div>

      <Download />

      <div className="flex flex-col gap-5">
        <div className="flex flex-col gap-2">
          <h2 className="text-lg sm:text-xl font-[600]">Linux Installation</h2>

          <p className="text-sm opacity-70">
            Follow these steps to install C#Studio on your system.
          </p>
        </div>

        <div className="flex flex-col gap-2">
          <h3 className="font-semibold">Before you start</h3>

          <ol className="list-decimal pl-5 flex flex-col gap-2 text-sm sm:text-base marker:text-accent">
            <li>Choose and download your preferred package above.</li>
            <li>Open your terminal.</li>
            <li>
              Navigate to your Downloads folder:
              <Command>cd ~/Downloads</Command>
            </li>
            <li>Follow the installation instructions below.</li>
          </ol>
        </div>

        <div className="flex flex-col gap-6">
          <InstallOption
            title="Universal installer (.run)"
            description="Works across most Linux distributions."
            commands={[
              "chmod +x csharp-studio-linux-x64.run",
              "./csharp-studio-linux-x64.run",
            ]}
          />

          <InstallOption
            title="AppImage"
            description="Portable application package."
            commands={[
              "chmod +x CSharpStudio-x86_64.AppImage",
              "./CSharpStudio-x86_64.AppImage",
            ]}
          />

          <InstallOption
            title="Debian / Ubuntu (.deb)"
            description="Install using the APT package manager."
            commands={["sudo apt install ./csharp-studio_0.1.2_amd64.deb"]}
          />

          <InstallOption
            title="Fedora / RHEL (.rpm)"
            description="Install using the DNF package manager."
            commands={["sudo dnf install ./csharp-studio-0.1.2.x86_64.rpm"]}
          />
        </div>
      </div>

      <div className="border-t border-white/10 pt-5 flex flex-col gap-2">
        <h3 className="font-semibold">Need another version?</h3>

        <p className="text-sm opacity-70">
          Browse previous releases, release notes and checksums.
        </p>

        <a
          href="https://github.com/abduli-mp/csharpstd/releases"
          target="_blank"
          rel="noopener noreferrer"
          className="text-sm text-accent hover:underline underline-offset-4 w-fit"
        >
          View all C#Studio releases →
        </a>
      </div>
    </section>
  );
}
