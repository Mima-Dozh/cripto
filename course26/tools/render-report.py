"""Build the coursework PDF from output/report-source/report-content.json.
Requires reportlab and Times New Roman; no docs/ directory is used.
"""
from pathlib import Path
import json,html,re
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.lib import colors
from reportlab.lib.enums import TA_LEFT,TA_CENTER,TA_JUSTIFY
from reportlab.lib.pagesizes import A4
from reportlab.lib.styles import ParagraphStyle
from reportlab.lib.units import mm
from reportlab.platypus import BaseDocTemplate,PageTemplate,Frame,Paragraph,Spacer,PageBreak,KeepTogether,Table,TableStyle,Flowable
from reportlab.platypus.tableofcontents import TableOfContents
from reportlab.graphics.shapes import Drawing,Rect,String,Line,Polygon
from reportlab.graphics import renderSVG
from reportlab.graphics.barcode.qr import QrCodeWidget
ROOT=Path(__file__).resolve().parents[1];OUT=ROOT/'output/pdf';OUT.mkdir(parents=True,exist_ok=True)
r=json.loads((ROOT/'output/report-source/report-content.json').read_text())
fonts=Path('/System/Library/Fonts/Supplemental')
for name,file in [('TNR','Times New Roman.ttf'),('TNR-Bold','Times New Roman Bold.ttf'),('TNR-Italic','Times New Roman Italic.ttf')]:pdfmetrics.registerFont(TTFont(name,str(fonts/file)))
pdfmetrics.registerFontFamily('TNR',normal='TNR',bold='TNR-Bold',italic='TNR-Italic',boldItalic='TNR-Bold')
W,H=A4;LEFT=20*mm;RIGHT=15*mm;TOP=15*mm;BOTTOM=15*mm;CW=W-LEFT-RIGHT
body=ParagraphStyle('Body',fontName='TNR',fontSize=14,leading=16.1,alignment=TA_JUSTIFY,firstLineIndent=12.5*mm,spaceAfter=6,allowWidows=0,allowOrphans=0)
head=ParagraphStyle('Heading',parent=body,fontSize=16,leading=24,alignment=TA_LEFT,firstLineIndent=0,spaceBefore=10,spaceAfter=8,keepWithNext=True)
center=ParagraphStyle('Center',parent=body,alignment=TA_CENTER,firstLineIndent=0,spaceAfter=8)
caption=ParagraphStyle('Caption',fontName='TNR-Italic',fontSize=12,leading=12,alignment=TA_CENTER,spaceBefore=6,spaceAfter=10)
tablecap=ParagraphStyle('TableCaption',parent=caption,alignment=TA_LEFT,spaceBefore=10)
cell=ParagraphStyle('Cell',parent=body,alignment=TA_LEFT,firstLineIndent=0,spaceAfter=0,spaceBefore=0)
refstyle=ParagraphStyle('Reference',parent=body,alignment=TA_LEFT,firstLineIndent=0,spaceAfter=4,splitLongWords=True)
tocstyle=ParagraphStyle('TOC',fontName='TNR',fontSize=14,leading=16.1,spaceBefore=0,spaceAfter=0,firstLineIndent=0,rightIndent=20)
def norm(text):return text.replace('—','-').replace('–','-').replace('\u2011','-').replace('\u00a0',' ')
def safe(text):return html.escape(norm(text))
def P(text,style=body):return Paragraph(safe(text),style)

class Equation(Flowable):
 """Standalone vector PDF form, with editable math markup in the JSON source."""
 def __init__(self,markup,number):
  super().__init__();self.markup=markup;self.number=number
  self.spaceBefore=5;self.spaceAfter=9
 def wrap(self,availWidth,availHeight):
  self.width=availWidth
  markup=self.markup.replace('⊕','<font name="Symbol">⊕</font>')
  self.formula=Paragraph(markup,ParagraphStyle('Math',fontName='TNR',fontSize=14,leading=22,alignment=TA_CENTER))
  _,height=self.formula.wrap(availWidth-48,availHeight)
  self.height=max(28,height+6)
  return self.width,self.height
 def draw(self):
  c=self.canv;name=f'equation-{self.number}'
  c.beginForm(name,0,0,self.width,self.height)
  self.formula.drawOn(c,16,(self.height-self.formula.height)/2)
  c.setFont('TNR',14);c.drawRightString(self.width,self.height/2-5,f'({self.number})')
  c.endForm();c.doForm(name)

def repository_qr():
 widget=QrCodeWidget(r['repository'],barLevel='M',barBorder=4)
 bounds=widget.getBounds();size=150
 d=Drawing(size,size,transform=[size/(bounds[2]-bounds[0]),0,0,size/(bounds[3]-bounds[1]),0,0])
 d.add(widget);d.hAlign='CENTER';return d

def arrow(d,x1,y1,x2,y2):
 import math
 d.add(Line(x1,y1,x2,y2,strokeWidth=1,strokeColor=colors.black))
 a=math.atan2(y2-y1,x2-x1);size=5
 pts=[x2,y2,x2-size*math.cos(a-.45),y2-size*math.sin(a-.45),x2-size*math.cos(a+.45),y2-size*math.sin(a+.45)]
 d.add(Polygon(pts,fillColor=colors.black,strokeColor=colors.black))
def box(d,x,y,w,h,lines):
 d.add(Rect(x,y,w,h,fillColor=colors.white,strokeColor=colors.black,strokeWidth=.8))
 for i,line in enumerate(lines):d.add(String(x+w/2,y+h/2+(len(lines)-1)*8-i*16,norm(line),textAnchor='middle',fontName='TNR',fontSize=12))
def architecture():
 d=Drawing(490,320)
 box(d,0,244,140,68,['Браузер','KeyExchange','MessageTransfer'])
 box(d,175,244,140,68,['C# API','gRPC / gRPC-Web','ChatApplication'])
 box(d,350,244,140,68,['SQLite: очередь,','статусы, аккаунты','Redis: сессии'])
 arrow(d,140,279,175,279);arrow(d,175,269,140,269);arrow(d,315,279,350,279)
 box(d,0,148,140,60,['IndexedDB','ключи, сообщения','части, комнаты'])
 arrow(d,70,244,70,208)
 box(d,175,148,140,60,['Producer worker','запись фрагментов','publisher confirms'])
 box(d,350,148,140,60,['Consumer worker','чтение, ACK','повторная доставка'])
 arrow(d,245,244,245,208);arrow(d,290,244,420,208)
 box(d,175,44,315,60,['RabbitMQ','Direct exchange на комнату','Две очереди; адресат в recipient'])
 arrow(d,245,148,245,104);arrow(d,420,104,420,148)
 d.add(String(245,13,'Шифрование и расшифрование выполняются в браузере',textAnchor='middle',fontName='TNR',fontSize=12))
 return d

def delivery():
 d=Drawing(490,238)
 box(d,0,166,145,62,['1. Отправитель','блок 16 байт','HMAC'])
 box(d,172,166,145,62,['2. API и producer','SQLite outbox','затем RabbitMQ'])
 box(d,345,166,145,62,['3. Consumer и API','фрагмент','и квитанция'])
 box(d,345,54,145,62,['4. Получатель','проверка HMAC','блок в IndexedDB'])
 box(d,172,54,145,62,['5. Последний блок','сборка и запись','затем ACK'])
 box(d,0,54,145,62,['6. Сервер','SQLite: delivered','RabbitMQ: ACK'])
 arrow(d,145,197,172,197);arrow(d,317,197,345,197);arrow(d,417,166,417,116);arrow(d,345,85,317,85);arrow(d,172,85,145,85)
 d.add(String(245,18,'До ACK возможна повторная доставка; клиент устраняет дубли',textAnchor='middle',fontName='TNR',fontSize=12))
 return d
# Drawings and captions share the same numbering as the main document.
exec((ROOT/'tools/report-figures.py').read_text())
figs={'architecture':architecture(),'delivery':delivery(), 'pipeline':pipeline(),
      'idb':idb_schema(), 'sqlrooms':rooms_schema(), 'sqldelivery':delivery_schema(), 'rpc_auth':rpc_auth(), 'rpc_keys':rpc_keys(), 'rpc_messages':rpc_messages(), 'api_broker':api_broker(), 'repository_qr':repository_qr()}
figure_titles={'architecture':'Архитектура комплекса приложений',
 'delivery':'Сохранение блока и подтверждение доставки',
 'pipeline':'Шифрование и отправка с ограниченной очередью',
 'idb':'Клиентская IndexedDB версии 3',
 'sqlrooms':'SQLite: пользователи, комнаты и миграции',
 'sqldelivery':'SQLite: блоки сообщения и квитанции',
 'rpc_auth':'Взаимодействие ручек регистрации и авторизации',
 'rpc_keys':'Создание комнаты и согласование ключей',
 'rpc_messages':'Передача блока, подтверждение и управление чатом',
 'api_broker':'Взаимодействие API, хранилища и RabbitMQ при передаче блока', 'repository_qr':'QR-код репозитория'}

class ReportDoc(BaseDocTemplate):
 def __init__(self,path):
  super().__init__(str(path),pagesize=A4,leftMargin=LEFT,rightMargin=RIGHT,topMargin=TOP,bottomMargin=BOTTOM,title=r['title'],author=r['student'],subject='Курсовой проект по основам криптографии Вариант 26')
  self.addPageTemplates(PageTemplate(id='main',frames=[Frame(LEFT,BOTTOM,CW,H-TOP-BOTTOM,leftPadding=0,rightPadding=0,topPadding=0,bottomPadding=0)],onPage=self.footer))
  self.heading_pages={}
 def footer(self,c,doc):
  if doc.page>1:
   c.saveState();c.setFont('TNR',12);c.drawCentredString(W/2,8*mm,str(doc.page));c.restoreState()
 def afterFlowable(self,f):
  if hasattr(f,'bookmark'):
   text=f.getPlainText();key=f.bookmark
   self.notify('TOCEntry',(0,text,self.page));self.heading_pages[text]=self.page

story=[]
story+=[Spacer(1,5*mm),P(r['institution'],center),Spacer(1,7*mm),P('Кафедра '+r['department'],center),Spacer(1,17*mm)]
title=ParagraphStyle('Title',parent=center,fontSize=16,leading=24)
story+=[P('ПОЯСНИТЕЛЬНАЯ ЗАПИСКА',title),P('к курсовому проекту',center),P('по дисциплине «Основы криптографии»',center),Spacer(1,8*mm),P(r['title'],title),P('Вариант 26',center),P('MAGENTA и Twofish',center),Spacer(1,22*mm)]
author=ParagraphStyle('Author',parent=body,alignment=TA_LEFT,firstLineIndent=0,leftIndent=70*mm,leading=22)
story += [P('Выполнил: '+r['student'],author),P('Группа: '+r['group'],author),P('Проверил: '+r['teacher'],author),P('Оценка: ................................',author),Spacer(1,14*mm),P('Москва '+r['year'],center),PageBreak(),P('Содержание',head)]
toc=TableOfContents();toc.levelStyles=[tocstyle];toc.dotsMinLevel=0;story +=[toc,PageBreak()]
figure_no=table_no=equation_no=0
appendix_figure_no=0
for i,s in enumerate(r['sections']):
 if s.get('major') and i>0:story.append(PageBreak())
 h=P(s['title'],head);h.bookmark='section-'+str(i);story.append(h)
 for paragraph_index,text in enumerate(s['paragraphs']):
  if isinstance(text,dict):
   equation_no+=1;story.append(Equation(text['equation'],equation_no))
  else:
   paragraph=P(text,refstyle if s['title']=='Список использованных источников' else body)
   if paragraph_index+1<len(s['paragraphs']) and isinstance(s['paragraphs'][paragraph_index+1],dict):
    paragraph.keepWithNext=True
   story.append(paragraph)
 for f in s.get('figures', [s['figure']] if s.get('figure') else []):
  if s['title'].startswith('Приложение А'):
   appendix_figure_no+=1;label=f'А.{appendix_figure_no}'
  else:
   figure_no+=1;label=str(figure_no)
  story.append(KeepTogether([Spacer(1,5),figs[f],P(f'Рисунок {label}. {figure_titles[f]}',caption)]))
 for t in s.get('tables',[]):
  table_no+=1;data=[[P(x,cell) for x in t['headers']]]+[[P(x,cell) for x in row] for row in t['rows']]
  widths=[CW*.46,CW*.54] if len(t['headers'])==2 else [CW*.40,CW*.25,CW*.35]
  if i==2:widths=[CW*.34,CW*.33,CW*.33]
  tab=Table(data,colWidths=widths,hAlign='CENTER');tab.setStyle(TableStyle([('GRID',(0,0),(-1,-1),.5,colors.black),('VALIGN',(0,0),(-1,-1),'TOP'),('LEFTPADDING',(0,0),(-1,-1),6),('RIGHTPADDING',(0,0),(-1,-1),6),('TOPPADDING',(0,0),(-1,-1),7),('BOTTOMPADDING',(0,0),(-1,-1),7)]))
  story.append(KeepTogether([P(f'Таблица {table_no}. '+t['caption'],tablecap),tab,Spacer(1,10)]))
doc=ReportDoc(OUT/'course26-report.staged.pdf');doc.multiBuild(story)
(OUT/'course26-report.staged.pdf').replace(OUT/'course26-report.pdf')
(ROOT/'output/report-source/page-map.json').write_text(json.dumps(doc.heading_pages,ensure_ascii=False,indent=2))
print('Created',OUT/'course26-report.pdf');print(json.dumps(doc.heading_pages,ensure_ascii=False,indent=2))
