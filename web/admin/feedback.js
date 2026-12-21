import { $, icon, refreshIcons, showConflict } from "./ui.js";

const statuses = ["全部反馈", "待处理", "处理中", "已解决"];
const categories = ["问题报告", "功能建议", "使用咨询"];
const colors = ["#12868a", "#ca770c", "#3979db", "#159365"];
const typeColors = ["#cf5261", "#795bc9", "#247fbc"];
const folders = ["收件箱", "已标星", "已归档"];
const folderIcons = ["inbox", "star", "archive"];
const ticket = $("#ticket");
const form = ticket.querySelector("form");

let records = [],
  admins = [],
  results = [];
let folder = 0,
  filter = 0,
  page = 1,
  newest = true;
let current;

function belongs(row, index) {
  if (index === 2) return row.archived;
  if (row.archived) return false;
  return index !== 1 || row.star;
}

function formatDate(value) {
  return new Date(value).toLocaleString("zh-CN", {
    dateStyle: "short",
    timeStyle: "short",
  });
}

function rowFor(item) {
  const row = document.createElement("tr");
  row.dataset.id = item.id;
  const star = document.createElement("button");
  star.classList.toggle("star", Boolean(item.star));
  star.dataset.star = "";
  star.ariaLabel = "标星";
  star.setAttribute("aria-pressed", String(Boolean(item.star)));
  star.innerHTML = icon("star");
  row.insertCell().append(star);
  const title = document.createElement("button");
  title.className = "title";
  title.textContent = item.title;
  row.insertCell().append(title);
  const category = document.createElement("span");
  category.className = "tag";
  category.style.setProperty("--color", typeColors[item.type]);
  category.textContent = categories[item.type];
  row.insertCell().append(category);
  row.insertCell().textContent = item.source;
  row.insertCell().textContent = item.version ? "v" + item.version : "—";
  row.insertCell().textContent = item.assignee || "未分配";
  const status = document.createElement("span");
  status.className = "state";
  status.style.setProperty("--color", colors[item.status]);
  status.textContent = statuses[item.status];
  row.insertCell().append(status);
  row.insertCell().textContent = formatDate(item.date);
  row.insertCell().innerHTML = icon("chevron-right");
  return row;
}

function render() {
  $("#folders").innerHTML = folders
    .map((name, i) => {
      const count = records.filter((r) => belongs(r, i)).length;
      return `<button data-folder="${i}" class="${folder === i ? "active" : ""}">${icon(folderIcons[i])}${name}<span>${count}</span></button>`;
    })
    .join("");
  const term = $("#query").value.trim().toLowerCase();
  const owner = $("#owner").value;
  const type = $("#types").value;
  const source = $("#source").value;
  const pool = records.filter(
    (row) =>
      belongs(row, folder) &&
      (!type || row.type === Number(type)) &&
      (!source || row.source === source) &&
      (!owner || (row.assignee || "@unassigned") === owner) &&
      ("#" + row.id + " " + row.title + " " + row.text)
        .toLowerCase()
        .includes(term),
  );
  $("#metrics").innerHTML = statuses
    .map((label, i) => {
      const count = pool.filter((r) => !i || r.status === i).length;
      const symbol = icon(["inbox", "clock", "loader", "circle-check"][i]);
      return `<button data-filter="${i}" class="${filter === i ? "selected" : ""}" style="--color:${colors[i]}">
        <div class="caption"><i>${symbol}</i>${label}</div><strong>${count}</strong>
      </button>`;
    })
    .join("");
  results = pool.filter((row) => !filter || row.status === filter);
  results.sort((a, b) => (newest ? b.id - a.id : a.id - b.id));
  const pages = Math.ceil(results.length / 8);
  page = Math.min(page, pages || 1);
  const tbody = $("#feedback tbody");
  tbody.replaceChildren(...results.slice((page - 1) * 8, page * 8).map(rowFor));
  if (!results.length) {
    const cell = tbody.insertRow().insertCell();
    cell.colSpan = 9;
    cell.className = "empty";
    cell.textContent = records.length
      ? "没有符合条件的反馈"
      : "暂未收到用户反馈";
  }
  $("#total").textContent = "共 " + results.length + " 条反馈";
  const pagination = $("#pages");
  pagination.replaceChildren();
  for (let i = 1; i <= pages; i++) {
    if (i > 1 && i < pages && Math.abs(i - page) > 2) continue;
    const button = document.createElement("button");
    button.dataset.page = i;
    button.classList.toggle("active", i === page);
    button.textContent = i;
    pagination.append(button);
  }
  refreshIcons();
}

function resetPage() {
  page = 1;
  render();
}

function resetFilters() {
  filter = 0;
  $("#query").value = "";
  $("#source").value = "";
  $("#types").value = "";
  $("#owner").value = "";
  resetPage();
}

export function clearFeedback() {
  ticket.close();
  form.reset();
  current = undefined;
  records = [];
  admins = [];
  folder = 0;
  newest = true;
  $("#sort").innerHTML = icon("arrow-down-wide-narrow") + "最新优先";
  $("#owner").replaceChildren();
  $("#assignee").replaceChildren();
  for (const field of [
    "#ticket-title",
    "#number",
    "#info",
    "#detail",
    "#contact",
    "#ticket [role=alert]",
  ]) {
    $(field).textContent = "";
  }
  resetFilters();
}

export function setFeedback(state) {
  records = state.feedback;
  admins = state.admins;
  const owner = $("#owner");
  const prior = owner.value;
  owner.replaceChildren(
    new Option("全部负责人", ""),
    new Option("未分配", "@unassigned"),
    ...admins.map((name) => new Option(name, name)),
  );
  if (admins.includes(prior) || prior === "@unassigned") owner.value = prior;
  if (ticket.open && current) {
    const row = records.find((r) => r.id === current.id);
    if (!row || row.revision !== current.revision) {
      showConflict(
        ticket,
        row
          ? [
              "最新状态 " + statuses[row.status],
              "负责人 " + (row.assignee || "未分配"),
              "内部备注 " + row.note,
              "公开回复 " + row.reply,
            ].join("\n")
          : "记录已移除",
      );
    }
  }
  render();
}

function showTicket(row) {
  current = row;
  $("#number").textContent = "反馈详情  #" + row.id;
  $("#ticket-title").textContent = row.title;
  $("#info").textContent = [
    categories[row.type],
    row.source,
    row.version,
    formatDate(row.date),
  ]
    .filter(Boolean)
    .join(" · ");
  $("#detail").textContent = row.text;
  $("#contact").textContent = row.contact
    ? "联系方式  " + row.contact
    : "未提供联系方式";
  $("#status").value = row.status;
  $("#note").value = row.note;
  $("#reply").value = row.reply;
  $("#assignee").replaceChildren(
    new Option("未分配", ""),
    ...admins.map((name) => new Option(name, name)),
  );
  $("#assignee").value = row.assignee || "";
  $("#archive").textContent = row.archived ? "移回收件箱" : "归档";
  ticket.querySelector('[role="alert"]').textContent = "";
  ticket.showModal();
}

function exportCsv() {
  const rows = [
    [
      "编号",
      "标题",
      "内容",
      "类型",
      "来源",
      "版本",
      "负责人",
      "状态",
      "时间",
      "内部备注",
      "公开回复",
    ],
    ...results.map((r) => [
      r.id,
      r.title,
      r.text,
      categories[r.type],
      r.source,
      r.version,
      r.assignee,
      statuses[r.status],
      r.date,
      r.note,
      r.reply,
    ]),
  ];
  const csv = rows
    .map((row) =>
      row
        .map((value) => {
          const text = String(value ?? "").replaceAll('"', '""');
          return (
            '"' + (/^(\s*[=+@-]|[\t\r\n])/.test(text) ? "'" : "") + text + '"'
          );
        })
        .join(","),
    )
    .join("\r\n");
  const link = document.createElement("a");
  link.href = URL.createObjectURL(
    new Blob(["\ufeff", csv], { type: "text/csv;charset=utf-8" }),
  );
  link.download = "Vector2D-用户反馈.csv";
  link.click();
  setTimeout(() => URL.revokeObjectURL(link.href), 1000);
}

export function startFeedback(save) {
  categories.forEach((name, index) => $("#types").add(new Option(name, index)));
  statuses
    .slice(1)
    .forEach((name, index) => $("#status").add(new Option(name, index + 1)));
  $("#query").oninput = resetPage;
  for (const selector of ["#types", "#source", "#owner"])
    $(selector).onchange = resetPage;
  $("#sort").onclick = () => {
    newest = !newest;
    $("#sort").innerHTML = newest
      ? icon("arrow-down-wide-narrow") + "最新优先"
      : icon("arrow-up-wide-narrow") + "最早优先";
    resetPage();
  };
  $("#folders").onclick = (e) => {
    const button = e.target.closest("[data-folder]");
    if (!button) return;
    folder = Number(button.dataset.folder);
    resetFilters();
  };
  $("#metrics").onclick = (e) => {
    const button = e.target.closest("[data-filter]");
    if (!button) return;
    filter = Number(button.dataset.filter);
    resetPage();
  };
  $("#pages").onclick = (e) => {
    if (e.target.dataset.page) {
      page = Number(e.target.dataset.page);
      render();
    }
  };
  $("#feedback tbody").onclick = (e) => {
    const id = e.target.closest("tr")?.dataset.id;
    const row = records.find((r) => r.id === Number(id));
    if (!row) return;
    if (e.target.closest("[data-star]")) {
      save("feedback", { ...row, star: row.star ? 0 : 1 });
      return;
    }
    showTicket(row);
  };
  $("#archive").onclick = () => saveChanges(!current.archived);
  form.onsubmit = (e) => {
    e.preventDefault();
    saveChanges(current.archived);
  };
  function saveChanges(archived) {
    save(
      "feedback",
      {
        ...current,
        status: Number($("#status").value),
        archived: Number(archived),
        assignee: $("#assignee").value,
        note: $("#note").value,
        reply: $("#reply").value,
      },
      ticket,
    );
  }
  $("#download").onclick = exportCsv;
}
