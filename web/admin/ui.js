import {
  createIcons,
  Inbox,
  Star,
  Archive,
  LayoutDashboard,
  Package,
  History,
  Library,
  BookOpen,
  Puzzle,
  Clock,
  CircleCheck,
  Loader,
  Download,
  Search,
  ArrowDownWideNarrow,
  ArrowUpWideNarrow,
  ChevronRight,
  X,
  Settings,
  LogOut,
} from "lucide";

const icons = {
  Inbox,
  Star,
  Archive,
  LayoutDashboard,
  Package,
  History,
  Library,
  BookOpen,
  Puzzle,
  Clock,
  CircleCheck,
  Loader,
  Download,
  Search,
  ArrowDownWideNarrow,
  ArrowUpWideNarrow,
  ChevronRight,
  X,
  Settings,
  LogOut,
};
export const $ = (selector) => document.querySelector(selector);
export const icon = (name) => '<i data-lucide="' + name + '"></i>';
export function refreshIcons() {
  createIcons({ icons });
}

export function showConflict(dialog, changes) {
  const panel = dialog.querySelector('[role="alert"]');
  panel.replaceChildren();
  const notice = document.createElement("p");
  notice.textContent =
    "另一位管理员已更新此记录。当前草稿已保留，请复制需要的内容，再关闭并重新打开记录。";
  const details = document.createElement("pre");
  details.textContent = changes;
  panel.append(notice, details);
}
