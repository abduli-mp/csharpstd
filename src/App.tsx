import { BrowserRouter, Routes, Route } from "react-router-dom";
import "./App.css";
import DownloadPage from "./pages/download_page";
import Home from "./pages/Home";
import Footer from "./components/Footer";

function App() {
  return (
    <BrowserRouter>
      <Routes>
        <Route path="/" element={<Home />} />
        <Route path="/download" element={<DownloadPage />} />
      </Routes>
      <Footer />
    </BrowserRouter>
  );
}

export default App;
