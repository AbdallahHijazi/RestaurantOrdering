#let invoice = json("data.json")
#let caption(ar, en) = if invoice.arabic { ar } else { en }
#set page(paper: "a4", margin: 17mm)
#set text(font: "Cairo", size: 10pt,
  lang: if invoice.arabic { "ar" } else { "en" }, dir: if invoice.arabic { rtl } else { ltr })
#let latin(value) = text(dir: ltr, value)
#let field(name, value) = block([#strong(name) #value])
#heading(level: 1, caption("فاتورة", "Invoice"))
#latin(invoice.number)
#if invoice.status == "void" { block(strong(caption("فاتورة ملغاة", "Voided invoice"))) }
#field(caption("العميل", "Customer"), invoice.customer)
#latin(invoice.email)
#field(caption("الباقة", "Plan"), invoice.plan)
#field(caption("تاريخ الإصدار", "Issued"), latin(invoice.issued))
#field(caption("تاريخ الاستحقاق", "Due"), latin(invoice.due))
#field(caption("العملة", "Currency"), latin(invoice.currency))
#v(6pt)
#table(
  columns: (2.5fr, 0.8fr, 1fr, 1fr, 1fr, 1fr), inset: 5pt,
  stroke: 0.4pt + luma(190),
  table.header(..(
    caption("البند", "Item"), caption("الكمية", "Quantity"), caption("سعر الوحدة", "Unit price"),
    caption("الخصم", "Discount"), caption("الضريبة", "Tax"), caption("الإجمالي", "Total"),
  ).map(strong)),
  ..invoice.lines.map(line => (line.first(), ..line.slice(1).map(latin))).flatten(),
)
#field(caption("مجموع الفاتورة", "Invoice total"), latin(invoice.total))
#field(caption("المدفوع", "Paid"), latin(invoice.paid))
#field(caption("الإشعارات الدائنة", "Credited"), latin(invoice.credited))
#field(caption("المستحق", "Outstanding"), latin(invoice.remaining))
