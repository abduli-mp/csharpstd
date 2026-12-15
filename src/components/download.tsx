import { FiDownload } from "react-icons/fi";

interface DownloadItem {
  name: string;
  format: string;
  description: string;
  file: string;
}

const release =
  "https://github.com/abduli-mp/csharpstd/releases/latest/download/";

const downloads: DownloadItem[] = [
  {
    name: "Universal installer",
    format: ".run",
    description: "Recommended",
    file: "csharp-studio-linux-x64.run",
  },
  {
    name: "AppImage",
    format: ".AppImage",
    description: "Portable",
    file: "CSharpStudio-x86_64.AppImage",
  },
  {
    name: "Debian / Ubuntu",
    format: ".deb",
    description: "For Debian nerds",
    file: "csharp-studio_0.1.2_amd64.deb",
  },
  {
    name: "Fedora / RHEL",
    format: ".rpm",
    description: "I use Fedora btw",
    file: "csharp-studio-0.1.2.x86_64.rpm",
  },
];

export default function Download() {
  return (
    <div className="flex flex-col gap-4">
      <div className="flex items-baseline justify-between">
        <h2 className="text-lg font-semibold">Available downloads</h2>

        <span className="text-xs opacity-50 font-mono">LINUX X86_64</span>
      </div>

      <div className="border-t border-white/10">
        {downloads.map((item) => (
          <div
            key={item.file}
            className="group flex items-center justify-between gap-4 py-4 border-b border-white/10"
          >
            <div className="min-w-0 flex flex-col gap-1">
              <h3 className="text-sm font-medium">{item.name}</h3>

              <p className="text-xs opacity-55">{item.description}</p>
            </div>

            <div className="flex items-center gap-4 shrink-0">
              <span className="hidden sm:block text-xs font-mono opacity-45">
                {item.format}
              </span>

              <a
                href={`${release}${item.file}`}
                download
                className="flex items-center gap-2 text-sm text-accent hover:underline underline-offset-4 whitespace-nowrap"
              >
                <FiDownload size={15} />
                Download
              </a>
            </div>
          </div>
        ))}
      </div>
    </div>
  );
}
